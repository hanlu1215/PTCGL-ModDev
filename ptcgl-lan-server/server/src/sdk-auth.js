'use strict';

const { randomBytes, randomUUID } = require('crypto');
const fs = require('fs');
const path = require('path');
const { readBody, sendJson, getBearer } = require('./http-util');
const { readTableStrings } = require('./flatbuffer-util');
const { encodeTokenResponse } = require('./flatbuffer-writer');

function b64url(input) {
  return Buffer.from(input).toString('base64url');
}

function randomId(prefix, bytes = 12) {
  return prefix + randomBytes(bytes).toString('hex');
}

/**
 * The SDK never verifies the JWT signature: StudioJwt only base64url-decodes the payload
 * into Dictionary<string,string> and reads claims (sub/app/cv/cc/did/exp/iat/iid/jti/psn/
 * sn/iss/reg/xid...). We therefore issue unsigned JWTs with all claims as strings.
 */
function makeJwt(claims) {
  const header = { alg: 'none', typ: 'JWT' };
  return b64url(JSON.stringify(header)) + '.' + b64url(JSON.stringify(claims)) + '.';
}

function decodeJwtPayload(token) {
  try {
    const parts = String(token || '').split('.');
    if (parts.length < 2) return null;
    return JSON.parse(Buffer.from(parts[1], 'base64url').toString('utf8'));
  } catch {
    return null;
  }
}

/**
 * SDK account service endpoints used by ClientNetworking.Client:
 *   POST /api/account/v1/external/token/register  (RegisterRequest FlatBuffers)
 *   POST /api/account/v1/external/token/auth      (AuthRequest FlatBuffers)
 *   POST /api/account/v1/external/token/refresh
 *   POST /api/account/v1/external/token/login     (LoginRequest FlatBuffers)
 * Responses are TokenResponse { AccessToken, AccountData }. Returned as JSON
 * (application/json), which CodecUtil supports alongside FlatBuffers.
 */
function createSdkAuth(store, config, log, capture) {
  const accounts = new Map();       // installationId -> { accountId, iid, name, deviceId, psn, clientVersion }
  const iidByAccount = new Map();   // accountId -> installationId
  const dataDir = (store && store.dataDir) || config.dataDir || '';
  const accountsFile = dataDir ? path.join(dataDir, 'sdk-accounts.json') : '';

  function saveAccounts() {
    if (!accountsFile) return;
    try {
      fs.mkdirSync(dataDir, { recursive: true });
      const tmp = accountsFile + '.tmp';
      fs.writeFileSync(tmp, JSON.stringify({ version: 1, accounts: [...accounts.values()] }, null, 2), 'utf8');
      fs.renameSync(tmp, accountsFile);
    } catch (err) {
      if (log) log.warn(`SDK accounts save failed: ${err.message}`);
    }
  }

  function loadAccounts() {
    if (!accountsFile || !fs.existsSync(accountsFile)) return;
    try {
      const data = JSON.parse(fs.readFileSync(accountsFile, 'utf8'));
      for (const acc of (data.accounts || [])) {
        if (!acc || !acc.accountId || !acc.iid) continue;
        accounts.set(acc.iid, acc);
        iidByAccount.set(acc.accountId, acc.iid);
      }
    } catch (err) {
      if (log) log.warn(`SDK accounts load failed: ${err.message}`);
    }
  }
  loadAccounts();

  function makeAccount(iid, accountId, name, deviceId, clientVersion) {
    const acc = {
      accountId: accountId || randomUUID(),
      iid,
      name: name || config.defaultPlayerName || 'LAN Trainer',
      deviceId: deviceId || 'lan-device',
      clientVersion: clientVersion || config.gameVersion || '1.45.1.1340455',
      psn: randomId('psn-', 8)
    };
    accounts.set(iid, acc);
    iidByAccount.set(acc.accountId, iid);
    saveAccounts();
    if (log) log.info(`SDK account ready: iid=${acc.iid} account=${acc.accountId} name=${acc.name}`);
    return acc;
  }

  function issue(acc) {
    const now = Math.floor(Date.now() / 1000);
    const claims = {
      sub: acc.accountId,
      app: 'rainier',
      cv: acc.clientVersion || config.gameVersion || '1.45.1.1340455',
      cc: 'US',
      dat: 'RPL',
      did: acc.deviceId,
      exp: String(now + 3600),
      iat: String(now),
      iid: acc.iid,
      jti: randomId('jti-', 10),
      psn: acc.psn,
      sn: acc.name,
      iss: 'lan',
      reg: 'lan',
      xid: acc.accountId
    };
    return makeJwt(claims);
  }

  function bearerContext(req) {
    const token = getBearer(req);
    if (!token) return { token: null, jwt: null, profile: null };
    const jwt = decodeJwtPayload(token);
    if (jwt) return { token, jwt, profile: null };
    let profile = null;
    try { profile = store && store.profileForAccess ? store.profileForAccess(token) : null; } catch { profile = null; }
    return { token, jwt: null, profile };
  }

  function resolveAccount(action, fields, ctx) {
    // 1) Existing SDK JWT (refresh/login) -> use its installation id.
    if (ctx.jwt && ctx.jwt.iid) {
      const existing = accounts.get(ctx.jwt.iid);
      if (existing) return existing;
    }

    // 2) PartyBar account bearer (the community HttpClient injects the PartyBar access token).
    const profile = ctx.profile || (ctx.jwt ? null : null);
    if (action === 'register') {
      const clientId = fields[0] || (ctx.jwt && ctx.jwt.iid) || randomId('inst-', 8);
      const existing = accounts.get(clientId);
      if (existing) {
        if (profile && profile.name) existing.name = profile.name;
        saveAccounts();
        return existing;
      }
      // Same PartyBar account on a fresh game installation / new clientId: reuse the
      // persisted SDK account (keyed by profile id) so account data stays attached.
      if (profile && profile.id && iidByAccount.has(profile.id)) {
        const prevIid = iidByAccount.get(profile.id);
        const reused = accounts.get(prevIid);
        if (reused) {
          accounts.delete(prevIid);
          reused.iid = clientId;
          if (profile.name) reused.name = profile.name;
          accounts.set(clientId, reused);
          iidByAccount.set(reused.accountId, clientId);
          saveAccounts();
          if (log) log.info(`SDK account reused for iid=${clientId} account=${reused.accountId} name=${reused.name}`);
          return reused;
        }
      }
      return makeAccount(clientId, profile ? profile.id : null, profile ? profile.name : null, fields[4] || null, fields[5] || null);
    }

    if (profile) {
      const knownIid = iidByAccount.get(profile.id);
      const existing = knownIid ? accounts.get(knownIid) : null;
      if (existing) {
        if (profile.name) existing.name = profile.name;
        saveAccounts();
        return existing;
      }
      return makeAccount(knownIid || randomId('inst-', 8), profile.id, profile.name, null, null);
    }

    // 3) Fallback: keep one local account per handoff/installation id.
    const fallbackId = (fields[0] || fields[2] || 'lan-local').toString();
    const existing = accounts.get(fallbackId);
    if (existing) return existing;
    return makeAccount(fallbackId, null, null, null, null);
  }

  function tokenResponse(acc) {
    return {
      accessToken: issue(acc),
      accountData: JSON.stringify({ accountId: acc.accountId, screenName: acc.name })
    };
  }

  function sendTokenResponse(res, acc) {
    const tr = tokenResponse(acc);
    const body = encodeTokenResponse(tr.accessToken, tr.accountData);
    res.writeHead(200, {
      'Content-Type': 'application/octet-stream',
      'Content-Length': body.length,
      'Cache-Control': 'no-store'
    });
    res.end(body);
  }

  return async function handleSdkAuth(req, res, url) {
    const path = url.pathname;
    const m = /\/account\/v1\/external\/token\/(register|auth|refresh|login)$/.exec(path);
    if (!m || req.method !== 'POST') return false;
    const action = m[1];
    const raw = await readBody(req, 256 * 1024).catch(() => Buffer.alloc(0));
    const fields = raw.length ? readTableStrings(raw) : [];
    const ctx = bearerContext(req);
    if (log) {
      const who = ctx.jwt ? 'jwt:iid=' + ctx.jwt.iid : (ctx.profile ? 'party:' + ctx.profile.id : 'none');
      log.info(`SDK token/${action} (${raw.length} bytes) fields=${JSON.stringify(fields.slice(0, 7))} auth=${who}`);
    }
    if (capture) capture.recordHttp(req.method, path + url.search, req.headers, raw);

    const acc = resolveAccount(action, fields, ctx);
    sendTokenResponse(res, acc);
    return true;
  };
}

module.exports = { createSdkAuth, makeJwt, decodeJwtPayload };

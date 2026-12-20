'use strict';

const crypto = require('crypto');
const fs = require('fs');
const path = require('path');

const COOKIE_NAME = 'ptcgl_admin_session';
const DEFAULT_SESSION_TTL_MS = 12 * 60 * 60 * 1000;

function hashPassword(password, salt) {
  return crypto.scryptSync(String(password), salt, 32).toString('hex');
}

function parseCookies(header) {
  const out = {};
  if (!header) return out;
  for (const part of String(header).split(';')) {
    const idx = part.indexOf('=');
    if (idx < 0) continue;
    const name = part.slice(0, idx).trim();
    if (!name) continue;
    out[name] = part.slice(idx + 1).trim();
  }
  return out;
}

/**
 * Browser-side superuser (admin) authentication for the account-management page.
 * Credentials are loaded from:
 *   1. config.adminUsername + config.adminPassword / PTCGL_LAN_ADMIN_USERNAME + PTCGL_LAN_ADMIN_PASSWORD
 *      (optional compose/env overrides; password is hashed in memory)
 *   2. <dataDir>/admin-credentials.json (persisted override)
 *   3. server/seed/admin-credentials.json (shipped with the image; salt + scrypt hash only)
 *
 * Sessions are random bearer tokens kept in memory and delivered via an HttpOnly,
 * SameSite=Strict cookie; restarting the server invalidates all admin sessions.
 */
class AdminAuth {
  constructor({ config = {}, log } = {}) {
    this.log = log;
    this.cookieName = COOKIE_NAME;
    this.ttlMs = DEFAULT_SESSION_TTL_MS;
    this.sessions = new Map();
    this.useSecureCookie = !!config.useTls;
    this.dataFile = config.dataDir ? path.join(config.dataDir, 'admin-credentials.json') : '';
    this.seedFile = path.join(__dirname, '..', 'seed', 'admin-credentials.json');
    this.overrideUsername = config.adminUsername
      ? String(config.adminUsername).trim()
      : String(process.env.PTCGL_LAN_ADMIN_USERNAME || '').trim();
    this.overridePassword = config.adminPassword
      ? String(config.adminPassword)
      : (process.env.PTCGL_LAN_ADMIN_PASSWORD || '');
    this.username = 'admin';
    this.passwordSalt = '';
    this.passwordHash = '';
    this.load();
  }

  load() {
    let record = null;
    if (this.overridePassword) {
      const salt = crypto.randomBytes(16).toString('hex');
      record = {
        username: this.overrideUsername || 'admin',
        passwordSalt: salt,
        passwordHash: hashPassword(this.overridePassword, salt)
      };
    } else {
      for (const file of [this.dataFile, this.seedFile]) {
        if (!file) continue;
        try {
          if (!fs.existsSync(file)) continue;
          const parsed = JSON.parse(fs.readFileSync(file, 'utf8'));
          if (parsed && typeof parsed.passwordSalt === 'string' && parsed.passwordSalt
            && typeof parsed.passwordHash === 'string' && /^[0-9a-f]{64}$/i.test(parsed.passwordHash)) {
            record = parsed;
            break;
          }
          if (this.log) this.log.warn(`admin credentials file is malformed: ${file}`);
        } catch (err) {
          if (this.log) this.log.warn(`failed to load admin credentials ${file}: ${err.message}`);
        }
      }
    }
    if (!record) {
      throw new Error('Admin credentials are not configured (missing server/seed/admin-credentials.json)');
    }
    this.username = this.overrideUsername || String(record.username || 'admin').trim() || 'admin';
    this.passwordSalt = String(record.passwordSalt);
    this.passwordHash = String(record.passwordHash);
  }

  verify(username, password) {
    const nameBuf = Buffer.from(String(username || '').trim().toLowerCase(), 'utf8');
    const expectedNameBuf = Buffer.from(this.username.toLowerCase(), 'utf8');
    let nameOk = nameBuf.length === expectedNameBuf.length && nameBuf.length > 0;
    if (nameOk) nameOk = crypto.timingSafeEqual(nameBuf, expectedNameBuf);

    const candidate = Buffer.from(hashPassword(String(password || ''), this.passwordSalt), 'hex');
    let expected;
    try {
      expected = Buffer.from(this.passwordHash, 'hex');
    } catch {
      expected = Buffer.alloc(0);
    }
    const hashOk = candidate.length === expected.length
      && expected.length > 0
      && crypto.timingSafeEqual(candidate, expected);
    return nameOk && hashOk;
  }

  purgeExpired() {
    const now = Date.now();
    for (const [token, expiresAt] of this.sessions) {
      if (expiresAt <= now) this.sessions.delete(token);
    }
  }

  createSession() {
    this.purgeExpired();
    const token = crypto.randomBytes(32).toString('base64url');
    this.sessions.set(token, Date.now() + this.ttlMs);
    return token;
  }

  sessionToken(req) {
    const token = parseCookies(req.headers && req.headers.cookie)[this.cookieName];
    if (!token) return null;
    const expiresAt = this.sessions.get(token);
    if (!expiresAt) return null;
    if (expiresAt <= Date.now()) {
      this.sessions.delete(token);
      return null;
    }
    return token;
  }

  isAuthenticated(req) {
    return !!this.sessionToken(req);
  }

  destroySession(req) {
    const token = this.sessionToken(req);
    if (token) this.sessions.delete(token);
  }

  setSessionCookie(req, res, token) {
    const parts = [
      `${this.cookieName}=${token}`,
      'Path=/',
      'HttpOnly',
      'SameSite=Strict',
      `Max-Age=${Math.floor(this.ttlMs / 1000)}`
    ];
    if (this.useSecureCookie || (req.socket && req.socket.encrypted)) parts.push('Secure');
    res.setHeader('Set-Cookie', parts.join('; '));
  }

  clearSessionCookie(req, res) {
    const parts = [
      `${this.cookieName}=`,
      'Path=/',
      'HttpOnly',
      'SameSite=Strict',
      'Max-Age=0'
    ];
    if (this.useSecureCookie || (req.socket && req.socket.encrypted)) parts.push('Secure');
    res.setHeader('Set-Cookie', parts.join('; '));
  }
}

module.exports = { AdminAuth, COOKIE_NAME, hashPassword, parseCookies };

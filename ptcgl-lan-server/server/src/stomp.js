'use strict';

const crypto = require('crypto');
const { attachWebSocket } = require('./websocket');
const { encodeHeartbeatPayload } = require('./flatbuffer-writer');
const {
  encodeGetAllFriendsResponse,
  encodeFriendOnlineStatusNotification,
  encodeSignedMatchContext,
  encodeDirectMatchInvitation,
  encodeCancellationToken,
  encodeMatchmakingDenied,
  encodeMatchmakingCancelled
} = require('./flatbuffer-builder');
const {
  readTableStringField,
  tableTargetPos,
  tableString,
  tableBytes,
  tableInt64,
  rootTablePos
} = require('./flatbuffer-util');
const { decodeJwtPayload } = require('./sdk-auth');

function parseProposeDirectMatch(buf) {
  const root = rootTablePos(buf);
  if (root < 0) return { txid: 0n, targetAccountId: '', context: Buffer.alloc(0) };
  const targetTable = tableTargetPos(buf, root, 1);
  return {
    txid: tableInt64(buf, root, 0),
    targetAccountId: targetTable != null ? tableString(buf, targetTable, 0) : '',
    context: tableBytes(buf, root, 2)
  };
}

function parseCancelDirectMatch(buf) {
  const root = rootTablePos(buf);
  if (root < 0) return { targetAccountId: '', mmToken: '' };
  const targetTable = tableTargetPos(buf, root, 0);
  const ctxTable = tableTargetPos(buf, root, 1);
  return {
    targetAccountId: targetTable != null ? tableString(buf, targetTable, 0) : '',
    mmToken: ctxTable != null ? tableString(buf, ctxTable, 0) : '',
    issuedAt: ctxTable != null ? tableInt64(buf, ctxTable, 1) : 0n
  };
}

function parseAcceptDirectMatch(buf) {
  const root = rootTablePos(buf);
  if (root < 0) return { txid: 0n, sourceAccountId: '', mmToken: '' };
  const invTable = tableTargetPos(buf, root, 1);
  return {
    txid: tableInt64(buf, root, 0),
    sourceAccountId: invTable != null ? tableString(buf, invTable, 0) : '',
    mmToken: invTable != null ? tableString(buf, invTable, 1) : ''
  };
}

function matchmakingErrorJson(message) {
  return JSON.stringify({ error: 42040, message });
}

/**
 * Parse a STOMP frame from a Buffer message (may contain leading heart-beat newlines).
 * Returns null for empty/heartbeat frames.
 */
function parseStompFrame(buf) {
  let start = 0;
  while (start < buf.length && (buf[start] === 0x0a || buf[start] === 0x0d)) start++;
  if (start >= buf.length) return null;

  let headerEnd = -1;
  let sepLen = 0;
  for (let i = start; i < buf.length; i++) {
    if (buf[i] === 0x0a) {
      if (i + 1 < buf.length && buf[i + 1] === 0x0a) { headerEnd = i; sepLen = 2; break; }
      if (i + 3 < buf.length && buf[i + 1] === 0x0d && buf[i + 2] === 0x0a && buf[i + 3] === 0x0a) { headerEnd = i; sepLen = 4; break; }
    }
  }
  if (headerEnd < 0) {
    // Header-only frame without a blank line: treat up to NUL as header.
    const end = buf.indexOf(0, start);
    headerEnd = end < 0 ? buf.length : end;
    sepLen = 0;
  }
  const headerPart = buf.subarray(start, headerEnd);
  const lines = headerPart.toString('utf8').split(/\r?\n/);
  const command = (lines.shift() || '').trim();
  if (!command) return null;
  const headers = {};
  for (const line of lines) {
    const idx = line.indexOf(':');
    if (idx <= 0) continue;
    const key = line.slice(0, idx).trim();
    const rawVal = line.slice(idx + 1).trim();
    const value = rawVal.replace(/\\r/g, '\r').replace(/\\n/g, '\n').replace(/\\c/g, ':').replace(/\\\\/g, '\\');
    headers[key] = headers[key] === undefined ? value : headers[key] + ',' + value;
  }

  const bodyStart = headerEnd + sepLen;
  let body;
  if (headers['content-length'] !== undefined) {
    const cl = parseInt(headers['content-length'], 10);
    const n = Number.isFinite(cl) && cl >= 0 ? Math.min(cl, buf.length - bodyStart) : 0;
    body = Buffer.from(buf.subarray(bodyStart, bodyStart + n));
  } else {
    const nul = buf.indexOf(0, bodyStart);
    const end = nul < 0 ? buf.length : nul;
    body = Buffer.from(buf.subarray(bodyStart, end));
  }
  return { command, headers, body };
}

function buildFrame(command, headers, body) {
  const lines = [command];
  for (const [k, v] of Object.entries(headers || {})) {
    if (v === undefined || v === null) continue;
    lines.push(k + ':' + String(v).replace(/\\/g, '\\\\').replace(/\r/g, '\\r').replace(/\n/g, '\\n').replace(/:/g, '\\c'));
  }
  const head = Buffer.from(lines.join('\n') + '\n\n', 'utf8');
  const payload = Buffer.isBuffer(body) ? body : Buffer.from(body == null ? '' : String(body), 'utf8');
  return Buffer.concat([head, payload, Buffer.from([0])]);
}

/**
 * Minimal STOMP-over-WebSocket hub:
 *  - CONNECT/STOMP -> CONNECTED
 *  - SUBSCRIBE / UNSUBSCRIBE / SEND / DISCONNECT (with optional receipts)
 *  - SEND frames are fanned out to subscribers of the same destination.
 * This is transport-level plumbing for Phase 2 match protocol work and protocol capture.
 */
function createStompHub(config, log, capture, deps = {}) {
  const store = deps.store || null;
  const social = deps.social || null;
  const clients = new Map();     // conn -> { id, subs: Map(subId -> destination) }
  const destinations = new Map(); // destination -> Set(conn)
  const recent = [];
  let nextClientId = 1;
  let nextMessageId = 1;
  const directMatches = new Map(); // mmToken -> { mmToken, from, to, issuedAt, context }
  const matchmakingTxids = new Map(); // owner -> last BeginMatchmaking txid

  function sendPay(conn, pay, body) {
    sendFrame(conn, 'MESSAGE', {
      pay,
      'content-type': 'application/octet-stream',
      'content-length': String(body.length)
    }, body);
  }

  function connectionsForOwner(owner) {
    const out = [];
    if (!owner) return out;
    for (const [conn, s] of clients) {
      if (s && s.owner === owner && s.connected) out.push(conn);
    }
    return out;
  }

  function sendToOwner(owner, pay, body) {
    const conns = connectionsForOwner(owner);
    for (const c of conns) sendPay(c, pay, body);
    return conns.length;
  }

  function remember(entry) {
    recent.push(Object.assign({ time: new Date().toISOString() }, entry));
    if (recent.length > 200) recent.shift();
  }

  function sendReceipt(conn, headers, frame) {
    if (headers.receipt) {
      conn.sendBinary ? conn.sendBinary(buildFrame('RECEIPT', { 'receipt-id': headers.receipt }, '')) : null;
      void frame;
    }
  }

  function sendFrame(conn, command, headers, body) {
    conn.sendBinary(buildFrame(command, headers, body));
  }

  function subscribe(conn, headers) {
    const state = clients.get(conn);
    if (!state) return;
    const id = headers.id || 'sub-' + crypto.randomBytes(4).toString('hex');
    const destination = headers.destination || '';
    state.subs.set(id, destination);
    if (!destinations.has(destination)) destinations.set(destination, new Set());
    destinations.get(destination).add(conn);
    remember({ dir: 'sub', destination, id, client: state.id });
    if (log) log.info(`STOMP SUBSCRIBE ${destination} (id=${id})`);
    sendReceipt(conn, { receipt: headers.receipt });
  }

  function unsubscribe(conn, headers) {
    const state = clients.get(conn);
    if (!state) return;
    const id = headers.id;
    const destination = state.subs.get(id);
    if (destination !== undefined) {
      state.subs.delete(id);
      cleanupDestination(conn, destination);
      remember({ dir: 'unsub', destination, id, client: state.id });
    }
    sendReceipt(conn, { receipt: headers.receipt });
  }

  function cleanupDestination(conn, destination) {
    const set = destinations.get(destination);
    if (!set) return;
    const state = clients.get(conn);
    let stillSubscribed = false;
    if (state) {
      for (const d of state.subs.values()) if (d === destination) { stillSubscribed = true; break; }
    }
    if (!stillSubscribed) set.delete(conn);
    if (set.size === 0) destinations.delete(destination);
  }

  function broadcast(destination, headers, body) {
    const set = destinations.get(destination);
    if (!set) return 0;
    let count = 0;
    for (const conn of [...set]) {
      const state = clients.get(conn);
      if (!state) continue;
      for (const [subId, d] of state.subs) {
        if (d !== destination) continue;
        const outHeaders = Object.assign({}, headers, {
          destination,
          subscription: subId,
          'message-id': 'm-' + (nextMessageId++),
          'content-length': String(body.length)
        });
        sendFrame(conn, 'MESSAGE', outHeaders, body);
        count++;
      }
    }
    return count;
  }

  function onFrame(conn, parsed) {
    const state = clients.get(conn);
    if (!state) return;
    const { command, headers, body } = parsed;
    if (command === 'CONNECT' || command === 'STOMP') {
      state.connected = true;
      sendFrame(conn, 'CONNECTED', {
        version: '1.2',
        'heart-beat': '0,0',
        session: 'lan-' + state.id,
        server: 'ptcgl-lan/' + (config.version || '0.1.0')
      }, '');
      if (log) log.info(`STOMP CONNECT from ${conn.remoteAddress} (accept-version=${headers['accept-version'] || ''})`);
      remember({ dir: 'connect', command: 'CONNECT', client: state.id, headers: redactHeaders(headers) });
      if (capture) capture.recordStomp({ dir: 'connect', command: 'CONNECT', client: state.id, headers: redactHeaders(headers) });
      return;
    }
    if (command === 'SUBSCRIBE') { subscribe(conn, headers); return; }
    if (command === 'UNSUBSCRIBE') { unsubscribe(conn, headers); return; }
    if (command === 'DISCONNECT') {
      if (headers.receipt) sendFrame(conn, 'RECEIPT', { 'receipt-id': headers.receipt }, '');
      conn.close(1000, 'bye');
      return;
    }
    if (command === 'SEND') {
      const destination = headers.destination || '';
      const pay = headers.pay || '';
      const contentType = headers['content-type'] || 'application/octet-stream';
      const preview = body.length ? body.subarray(0, 1024).toString('base64') : '';
      remember({ dir: 'send', command: 'SEND', destination, pay, client: state.id, size: body.length, contentType, bodyPreviewBase64: preview });
      if (capture) capture.recordStomp({ dir: 'send', command: 'SEND', destination, pay, client: state.id, size: body.length, contentType, bodyPreviewBase64: preview });
      if (log) log.info(`STOMP SEND ${destination || pay} (${body.length} bytes, ${contentType})`);
      if (headers.receipt) sendFrame(conn, 'RECEIPT', { 'receipt-id': headers.receipt }, '');
      if (pay === 'HeartbeatPayload' || pay === 'Heartbeat') {
        // Reply with HeartbeatPayload carrying the current server epoch ms so the SDK
        // initializes ClientTimeProvider (fixes "Initial server time received" + craftable NRE).
        const hb = encodeHeartbeatPayload(Date.now());
        sendFrame(conn, 'MESSAGE', {
          pay: 'HeartbeatPayload',
          'content-type': 'application/octet-stream',
          'content-length': String(hb.length)
        }, hb);
        if (log) log.info(`STOMP reply HeartbeatPayload (${hb.length} bytes)`);
        return;
      }
      if (pay === 'GetAllFriendsRequest') {
        const friends = (social && state.owner) ? social.listFriends(state.owner) : [];
        const resp = encodeGetAllFriendsResponse(friends);
        sendFrame(conn, 'MESSAGE', {
          pay: 'GetAllFriendsResponse',
          'content-type': 'application/octet-stream',
          'content-length': String(resp.length)
        }, resp);
        if (log) log.info(`STOMP GetAllFriendsResponse -> ${friends.length} friends (owner=${state.owner || 'none'})`);
        return;
      }
      if (pay === 'GetFriendOnlineStatusRequest') {
        const targetId = readTableStringField(body, 0);
        let screenName = targetId;
        let online = false;
        if (social && state.owner) {
          const friend = social.listFriends(state.owner).find((f) => f.friendAccountId === targetId);
          if (friend) { screenName = friend.friendScreenName; online = true; }
        }
        const resp = encodeFriendOnlineStatusNotification({
          accountId: targetId,
          ptcsAccountId: targetId,
          screenName,
          online
        });
        sendFrame(conn, 'MESSAGE', {
          pay: 'FriendOnlineStatusNotification',
          'content-type': 'application/octet-stream',
          'content-length': String(resp.length)
        }, resp);
        return;
      }
      if (pay === 'ProposeDirectMatch') {
        const req = parseProposeDirectMatch(body);
        const now = Date.now();
        const mmToken = 'lan-' + crypto.randomBytes(8).toString('hex');
        const from = state.owner || '';
        const entry = {
          mmToken,
          from,
          to: req.targetAccountId || '',
          issuedAt: now,
          context: req.context
        };
        directMatches.set(mmToken, entry);
        // The client cannot cancel (and shows a stuck overlay) unless the server sends
        // SignedMatchContext; it stores it and echoes it back in CancelDirectMatch.
        const signed = encodeSignedMatchContext({
          mmToken,
          issuedAt: now,
          matchContext: req.context,
          signature: Buffer.alloc(0)
        });
        sendPay(conn, 'SignedMatchContext', signed);
        const invitation = encodeDirectMatchInvitation({
          sourceAccountId: from,
          mmToken,
          issuedAt: now,
          sharedContext: req.context,
          signature: Buffer.alloc(0),
          clientVersion: (config && config.gameVersion) || '1.45.1.1340455',
          timeOffsetSeconds: 0
        });
        const delivered = sendToOwner(entry.to, 'DirectMatchInvitation', invitation);
        if (log) log.info(`STOMP ProposeDirectMatch ${from || '?'} -> ${entry.to || '?'} token=${mmToken} delivered=${delivered}`);
        return;
      }
      if (pay === 'CancelDirectMatch') {
        const req = parseCancelDirectMatch(body);
        let entry = req.mmToken ? directMatches.get(req.mmToken) : null;
        if (!entry && state.owner) {
          for (const e of directMatches.values()) {
            if (e.from === state.owner) { entry = e; break; }
          }
        }
        const mmToken = req.mmToken || (entry && entry.mmToken) || '';
        if (entry) directMatches.delete(entry.mmToken);
        const token = encodeCancellationToken({ mmToken, issuedAt: Date.now(), signature: Buffer.alloc(0) });
        const target = (entry && entry.to) || req.targetAccountId || '';
        if (target) sendToOwner(target, 'CancellationToken', token);
        if (log) log.info(`STOMP CancelDirectMatch from=${state.owner || '?'} target=${target || '?'} token=${mmToken || '?'}`);
        return;
      }
      if (pay === 'AcceptDirectMatch') {
        const req = parseAcceptDirectMatch(body);
        let entry = req.mmToken ? directMatches.get(req.mmToken) : null;
        if (!entry && state.owner) {
          for (const e of directMatches.values()) {
            if (e.to === state.owner) { entry = e; break; }
          }
        }
        const mmToken = req.mmToken || (entry && entry.mmToken) || '';
        if (entry) directMatches.delete(entry.mmToken);
        const token = encodeCancellationToken({ mmToken, issuedAt: Date.now(), signature: Buffer.alloc(0) });
        const denied = encodeMatchmakingDenied({
          txid: req.txid,
          errorCode: 16100,
          message: matchmakingErrorJson('好友对战服务器尚未接入（Phase 2）：当前仅支持好友申请与挑战邀请，无法进入实际对局。')
        });
        sendPay(conn, 'MatchmakingDenied', denied);
        sendPay(conn, 'CancellationToken', token);
        const source = (entry && entry.from) || req.sourceAccountId || '';
        if (source) {
          sendToOwner(source, 'MatchmakingDenied', denied);
          sendToOwner(source, 'CancellationToken', token);
        }
        if (log) log.info(`STOMP AcceptDirectMatch from=${state.owner || '?'} source=${source || '?'} token=${mmToken || '?'} -> not supported yet`);
        return;
      }
      if (pay === 'BeginMatchmaking') {
        const root = rootTablePos(body);
        const txid = root >= 0 ? tableInt64(body, root, 0) : 0n;
        if (state.owner) matchmakingTxids.set(state.owner, txid);
        const denied = encodeMatchmakingDenied({
          txid,
          errorCode: 16100,
          message: matchmakingErrorJson('局域网服务器暂未接入排位/休闲匹配（Phase 2 后续实现）。')
        });
        sendPay(conn, 'MatchmakingDenied', denied);
        if (log) log.info(`STOMP BeginMatchmaking from=${state.owner || '?'} txid=${txid} -> denied (not implemented)`);
        return;
      }
      if (pay === 'CancelMatchmaking') {
        const root = rootTablePos(body);
        const reqTxid = root >= 0 ? tableInt64(body, root, 0) : 0n;
        const txid = reqTxid || (state.owner ? (matchmakingTxids.get(state.owner) || 0n) : 0n);
        sendPay(conn, 'MatchmakingCancelled', encodeMatchmakingCancelled(txid));
        if (log) log.info(`STOMP CancelMatchmaking from=${state.owner || '?'} txid=${txid}`);
        return;
      }
      broadcast(destination, { 'content-type': contentType }, body);
      return;
    }
    remember({ dir: 'unknown', command, client: state.id });
    if (log) log.warn(`Unhandled STOMP command: ${command}`);
  }

  function ownerFromConn(conn) {
    try {
      const raw = conn.requestHeaders && (conn.requestHeaders.authorization || conn.requestHeaders.Authorization);
      const m = raw ? /^Bearer\s+(.+)$/i.exec(String(raw).trim()) : null;
      if (!m) return null;
      const tok = m[1].trim();
      const jwt = decodeJwtPayload(tok);
      if (jwt && jwt.sub) return jwt.sub;
      if (store && store.profileForAccess) {
        const profile = store.profileForAccess(tok);
        if (profile && profile.id) return profile.id;
      }
    } catch { /* ignore */ }
    return null;
  }

  function onConnection(conn) {
    const state = { id: nextClientId++, subs: new Map(), connected: false, owner: ownerFromConn(conn) };
    clients.set(conn, state);
    conn.on('message', (payload) => {
      let parsed;
      try {
        parsed = parseStompFrame(payload);
      } catch (err) {
        if (log) log.warn(`STOMP parse error: ${err.message}`);
        return;
      }
      if (parsed) onFrame(conn, parsed);
    });
    conn.on('close', () => {
      const s = clients.get(conn);
      if (!s) return;
      for (const destination of new Set(s.subs.values())) cleanupDestination(conn, destination);
      clients.delete(conn);
      if (log) log.info(`STOMP client #${s.id} disconnected`);
    });
    conn.on('error', () => {});
  }

  const upgradeHandlers = [];
  attachWebSocket({ on: (ev, fn) => { if (ev === 'upgrade') upgradeHandlers.push(fn); } }, { paths: config.wsPaths, log }, onConnection);
  // The line above collects handlers; app attaches them to the real HTTP server.

  return {
    attach(server) {
      for (const fn of upgradeHandlers) server.on('upgrade', fn);
    },
    broadcast,
    recent: () => recent.slice(),
    stats: () => ({ clients: clients.size, destinations: [...destinations.keys()] })
  };
}

function redactHeaders(headers) {
  const out = {};
  for (const [k, v] of Object.entries(headers)) {
    if (/authorization|token|passcode|secret/i.test(k)) out[k] = '<redacted>';
    else out[k] = v;
  }
  return out;
}

module.exports = { parseStompFrame, buildFrame, createStompHub };

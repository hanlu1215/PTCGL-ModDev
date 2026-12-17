'use strict';

const crypto = require('crypto');
const { attachWebSocket } = require('./websocket');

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
function createStompHub(config, log, capture) {
  const clients = new Map();     // conn -> { id, subs: Map(subId -> destination) }
  const destinations = new Map(); // destination -> Set(conn)
  const recent = [];
  let nextClientId = 1;
  let nextMessageId = 1;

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
      const contentType = headers['content-type'] || 'application/octet-stream';
      const preview = body.length ? body.subarray(0, 1024).toString('base64') : '';
      remember({ dir: 'send', command: 'SEND', destination, client: state.id, size: body.length, contentType, bodyPreviewBase64: preview });
      if (capture) capture.recordStomp({ dir: 'send', command: 'SEND', destination, client: state.id, size: body.length, contentType, bodyPreviewBase64: preview });
      if (log) log.info(`STOMP SEND ${destination} (${body.length} bytes, ${contentType})`);
      if (headers.receipt) sendFrame(conn, 'RECEIPT', { 'receipt-id': headers.receipt }, '');
      broadcast(destination, { 'content-type': contentType }, body);
      return;
    }
    remember({ dir: 'unknown', command, client: state.id });
    if (log) log.warn(`Unhandled STOMP command: ${command}`);
  }

  function onConnection(conn) {
    const state = { id: nextClientId++, subs: new Map(), connected: false };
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
  attachWebSocket({ on: (ev, fn) => { if (ev === 'upgrade') upgradeHandlers.push(fn); } }, { paths: config.wsPaths }, onConnection);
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

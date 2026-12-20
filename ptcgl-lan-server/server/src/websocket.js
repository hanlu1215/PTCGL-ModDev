'use strict';

const crypto = require('crypto');
const { EventEmitter } = require('events');

const WS_GUID = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11';

function encodeFrame(opcode, payload) {
  const data = Buffer.isBuffer(payload) ? payload : Buffer.from(payload == null ? '' : String(payload), 'utf8');
  const len = data.length;
  let header;
  if (len < 126) {
    header = Buffer.alloc(2);
    header[1] = len;
  } else if (len < 65536) {
    header = Buffer.alloc(4);
    header[1] = 126;
    header.writeUInt16BE(len, 2);
  } else {
    header = Buffer.alloc(10);
    header[1] = 127;
    header.writeBigUInt64BE(BigInt(len), 2);
  }
  header[0] = 0x80 | (opcode & 0x0f);
  return Buffer.concat([header, data]);
}

/**
 * Minimal RFC 6455 WebSocket connection (server side), sufficient for STOMP over WebSocket.
 * Emits: 'message' (Buffer payload, isBinary), 'close', 'error'.
 */
class WebSocketConnection extends EventEmitter {
  constructor(socket) {
    super();
    this.socket = socket;
    this.closed = false;
    this.buffer = Buffer.alloc(0);
    this.fragments = [];
    this.fragmentOpcode = 0;
    this.remoteAddress = socket.remoteAddress;

    socket.on('data', (chunk) => this.onData(chunk));
    socket.on('close', () => this.onSocketClose());
    socket.on('error', (err) => {
      this.emit('error', err);
      this.onSocketClose();
    });
  }

  sendRaw(buffer) {
    if (this.closed || this.socket.destroyed) return false;
    try {
      this.socket.write(buffer);
      return true;
    } catch {
      return false;
    }
  }

  sendText(text) {
    return this.sendRaw(encodeFrame(0x1, Buffer.from(String(text), 'utf8')));
  }

  sendBinary(buffer) {
    return this.sendRaw(encodeFrame(0x2, buffer));
  }

  ping(payload = Buffer.alloc(0)) {
    return this.sendRaw(encodeFrame(0x9, payload));
  }

  close(code = 1000, reason = '') {
    if (this.closed) return;
    const body = Buffer.alloc(2 + Buffer.byteLength(reason));
    body.writeUInt16BE(code, 0);
    body.write(reason, 2);
    this.sendRaw(encodeFrame(0x8, body));
    this.closed = true;
    try { this.socket.end(); } catch { /* ignore */ }
  }

  onSocketClose() {
    if (this.closed && this._closeEmitted) return;
    this.closed = true;
    if (this._closeEmitted) return;
    this._closeEmitted = true;
    this.emit('close');
  }

  onData(chunk) {
    this.buffer = Buffer.concat([this.buffer, chunk]);
    while (true) {
      if (this.buffer.length < 2) return;
      const b0 = this.buffer[0];
      const b1 = this.buffer[1];
      const fin = (b0 & 0x80) !== 0;
      const opcode = b0 & 0x0f;
      const masked = (b1 & 0x80) !== 0;
      let len = b1 & 0x7f;
      let offset = 2;
      if (len === 126) {
        if (this.buffer.length < 4) return;
        len = this.buffer.readUInt16BE(2);
        offset = 4;
      } else if (len === 127) {
        if (this.buffer.length < 10) return;
        const big = this.buffer.readBigUInt64BE(2);
        if (big > BigInt(64 * 1024 * 1024)) {
          this.close(1009, 'message too big');
          return;
        }
        len = Number(big);
        offset = 10;
      }
      const maskLen = masked ? 4 : 0;
      if (this.buffer.length < offset + maskLen + len) return;
      let maskKey = null;
      if (masked) {
        maskKey = this.buffer.subarray(offset, offset + 4);
        offset += 4;
      }
      const payload = Buffer.from(this.buffer.subarray(offset, offset + len));
      this.buffer = this.buffer.subarray(offset + len);
      if (masked) {
        for (let i = 0; i < payload.length; i++) payload[i] ^= maskKey[i & 3];
      }
      this.onFrame(fin, opcode, payload);
      if (this.closed) return;
    }
  }

  onFrame(fin, opcode, payload) {
    if (opcode === 0x8) {
      // close
      this.sendRaw(encodeFrame(0x8, payload.subarray(0, 2)));
      this.closed = true;
      try { this.socket.end(); } catch { /* ignore */ }
      return;
    }
    if (opcode === 0x9) { this.sendRaw(encodeFrame(0xA, payload)); return; }
    if (opcode === 0xA) return; // pong

    if (opcode === 0x0) {
      this.fragments.push(payload);
    } else if (opcode === 0x1 || opcode === 0x2) {
      this.fragments = [payload];
      this.fragmentOpcode = opcode;
    } else {
      return;
    }
    if (!fin) return;
    const full = Buffer.concat(this.fragments);
    const op = opcode === 0x0 ? this.fragmentOpcode : opcode;
    this.fragments = [];
    this.emit('message', full, op === 0x2);
  }
}

/**
 * Create an HTTP(s) server 'upgrade' handler for the given WebSocket paths.
 */
function createWebSocketUpgradeHandler(options, onConnection) {
  const paths = Array.isArray(options.paths) ? options.paths : [options.path || '/ws'];
  const log = options.log;
  return function handleUpgrade(req, socket, head) {
    let url;
    try {
      url = new URL(req.url, 'http://localhost');
    } catch {
      socket.destroy();
      return;
    }
    if (options.shouldHandle && !options.shouldHandle(req, url)) return;
    if (log) log.info('WS upgrade request ' + url.pathname + ' from ' + socket.remoteAddress);
    if (!paths.includes(url.pathname)) {
      if (log) log.warn('WS upgrade rejected path: ' + url.pathname);
      socket.write('HTTP/1.1 404 Not Found\r\nConnection: close\r\n\r\n');
      socket.destroy();
      return;
    }
    const key = req.headers['sec-websocket-key'];
    if (!key || String(req.headers.upgrade || '').toLowerCase() !== 'websocket') {
      socket.write('HTTP/1.1 400 Bad Request\r\nConnection: close\r\n\r\n');
      socket.destroy();
      return;
    }
    const accept = crypto.createHash('sha1').update(key + WS_GUID).digest('base64');
    socket.write(
      'HTTP/1.1 101 Switching Protocols\r\n' +
      'Upgrade: websocket\r\n' +
      'Connection: Upgrade\r\n' +
      'Sec-WebSocket-Accept: ' + accept + '\r\n\r\n'
    );
    const conn = new WebSocketConnection(socket);
    conn.requestHeaders = req.headers;
    conn.requestPath = url.pathname;
    if (head && head.length) conn.onData(head);
    onConnection(conn, req, url);
  };
}

/**
 * Attach an HTTP(s) server 'upgrade' handler for the given WebSocket path.
 */
function attachWebSocket(server, options, onConnection) {
  const handler = createWebSocketUpgradeHandler(options, onConnection);
  server.on('upgrade', handler);
  return handler;
}

module.exports = { WebSocketConnection, attachWebSocket, createWebSocketUpgradeHandler, encodeFrame };

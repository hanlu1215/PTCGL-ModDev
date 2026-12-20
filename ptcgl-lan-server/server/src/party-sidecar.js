'use strict';

const fs = require('fs');
const path = require('path');
const http = require('http');
const net = require('net');
const crypto = require('crypto');
const { spawn } = require('child_process');
const { readBody, sendJson, sendEmpty, getBearer } = require('./http-util');
const { attachWebSocket } = require('./websocket');
const { decodeJwtPayload } = require('./sdk-auth');

function uuidD(value) {
  const s = String(value || '').trim();
  return /^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$/.test(s) ? s.toLowerCase() : null;
}

function hashHex(value) {
  return crypto.createHash('sha256').update(String(value)).digest('hex');
}

/**
 * Optional Quaxly.Party match-host sidecar.
 *
 * The Node server keeps serving account/auth/services/content HTTP APIs, and spawns the
 * .NET Quaxly.Party match engine as a child process on loopback. STOMP/WebSocket upgrades
 * are tunneled to `/connect` on the sidecar once it is ready. When the sidecar or the game
 * Managed assemblies / rainier-data are unavailable, the built-in STOMP hub remains in use.
 */
function createPartySidecar({ config, store, social, log }) {
  const internalPort = Number(config.internalPort) || 19242;
  const partyPort = Number(config.partyPort) || 5279;
  const secret = crypto.randomBytes(32).toString('base64url'); // 43 chars, required by Quaxly.Party.
  const wsPaths = Array.isArray(config.wsPaths) ? config.wsPaths : ['/ws', '/socket', '/websocket'];
  let available = false;
  let stopping = false;
  let child = null;
  let internalServer = null;
  let consoleConn = null;

  function partyDataDir() {
    if (config.partyDataDir) return path.resolve(config.partyDataDir);
    const base = config.dataDir ? path.resolve(config.dataDir) : path.resolve(process.cwd(), 'data');
    return path.join(base, 'party');
  }

  function resolveSession(token) {
    if (!token) return null;
    if (store && typeof store.sessionForAccess === 'function') {
      const rec = store.sessionForAccess(token);
      if (rec) {
        const userId = uuidD(rec.userId);
        if (userId) {
          return { userId, sessionId: rec.sessionId, expiresAt: rec.expiresAt };
        }
      }
    }
    const jwt = decodeJwtPayload(token);
    if (jwt && jwt.sub) {
      const userId = uuidD(jwt.sub);
      if (userId) {
        const exp = Number(jwt.exp);
        const expiresAt = Number.isFinite(exp) && exp > 0 ? exp * 1000 : Date.now() + 3600 * 1000;
        return {
          userId,
          sessionId: hashHex('sdk:' + (jwt.iid || '') + ':' + userId),
          expiresAt
        };
      }
    }
    return null;
  }

  function sendUnauthorized(res) {
    sendJson(res, 401, { code: 'UNAUTHENTICATED', message: 'Invalid or expired access token' });
  }

  function handleInternalRequest(req, res) {
    const url = new URL(req.url, 'http://127.0.0.1');
    const p = url.pathname;
    if (p === '/api/game/session' && req.method === 'GET') {
      const session = resolveSession(getBearer(req));
      if (!session) { sendUnauthorized(res); return; }
      sendJson(res, 200, {
        userId: session.userId,
        sessionId: session.sessionId,
        expiresAt: new Date(session.expiresAt).toISOString()
      });
      return;
    }
    if (p === '/api/game/friends' && req.method === 'GET') {
      const session = resolveSession(getBearer(req));
      if (!session) { sendUnauthorized(res); return; }
      const friends = social ? social.listFriends(session.userId) : [];
      sendJson(res, 200, friends.map((f) => ({
        id: uuidD(f.friendshipId) || f.friendshipId,
        peerId: uuidD(f.friendAccountId) || f.friendAccountId,
        name: String(f.friendScreenName || f.friendAccountId || 'Trainer')
      })));
      return;
    }
    if (p.startsWith('/api/party/archives/') && req.method === 'PUT') {
      readBody(req, 8 * 1024 * 1024).then(() => sendEmpty(res, 204)).catch(() => { try { res.destroy(); } catch { /* ignore */ } });
      return;
    }
    sendJson(res, 404, { code: 'NOT_FOUND', message: 'Not found' });
  }

  function consoleConfiguration() {
    return JSON.stringify({
      type: 'configuration',
      data: {
        account: `http://127.0.0.1:${internalPort}`,
        matchmaking: {
          rankedStandard: 'SimpleMatchmaker',
          casualStandard: 'SimpleMatchmaker',
          casualExpanded: 'SimpleMatchmaker'
        },
        fakePlayer: { enabled: false },
        allowedCards: { all: true }
      }
    });
  }

  function handleConsoleConnection(conn, req) {
    const auth = String(req.headers.authorization || '');
    if (auth !== 'Bearer ' + secret) {
      conn.close(1008, 'unauthorized');
      return;
    }
    if (consoleConn && !consoleConn.closed) {
      try { consoleConn.close(1000, 'replaced'); } catch { /* ignore */ }
    }
    consoleConn = conn;
    if (log) log.info('[party] console connected');
    conn.on('message', (payload) => {
      let msg;
      try { msg = JSON.parse(payload.toString('utf8')); } catch { return; }
      if (!msg || typeof msg !== 'object') return;
      if (msg.type === 'match') {
        const report = msg.data && msg.data.report;
        const id = report && report.id;
        if (id) conn.sendText(JSON.stringify({ type: 'matchAck', data: { matchId: id } }));
      }
    });
    conn.on('close', () => {
      if (consoleConn === conn) consoleConn = null;
      if (!stopping && log) log.warn('[party] console disconnected');
    });
    conn.on('error', () => {});
    conn.sendText(consoleConfiguration());
  }

  function startInternalServer() {
    return new Promise((resolve, reject) => {
      const server = http.createServer((req, res) => {
        try { handleInternalRequest(req, res); } catch (err) {
          if (log) log.warn('[party] internal request error: ' + (err && err.message ? err.message : err));
          if (!res.headersSent) sendJson(res, 500, { code: 'INTERNAL_ERROR', message: 'internal error' });
          else res.end();
        }
      });
      attachWebSocket(server, { paths: ['/api/party/connect'], log }, handleConsoleConnection);
      server.once('error', reject);
      server.listen(internalPort, '127.0.0.1', () => {
        server.removeListener('error', reject);
        internalServer = server;
        resolve(server);
      });
    });
  }

  function probePartyStatus() {
    return new Promise((resolve) => {
      const req = http.get({ host: '127.0.0.1', port: partyPort, path: '/status', timeout: 1000 }, (res) => {
        res.resume();
        res.on('end', () => resolve(res.statusCode === 200));
      });
      req.on('timeout', () => { req.destroy(); resolve(false); });
      req.on('error', () => resolve(false));
    });
  }

  async function start() {
    const partyDir = config.partyDir ? path.resolve(config.partyDir) : '';
    const dll = partyDir ? path.join(partyDir, 'Quaxly.Party.dll') : '';
    if (!dll || !fs.existsSync(dll)) return false;
    let managed = config.managedDir ? path.resolve(config.managedDir) : '';
    if (managed && !fs.existsSync(path.join(managed, 'MatchLogic.dll')) && fs.existsSync(path.join(managed, 'Managed', 'MatchLogic.dll'))) {
      managed = path.join(managed, 'Managed');
    }
    if (!managed || !fs.existsSync(path.join(managed, 'MatchLogic.dll'))) {
      if (log) log.warn('[party] match host skipped: game Managed assemblies not found (set RAINIER_ASSEMBLY_PATH / mount ./managed -> /opt/rainier.assembly)');
      return false;
    }
    const rainierData = config.rainierDataDir ? path.resolve(config.rainierDataDir) : '';
    if (!rainierData || !fs.existsSync(path.join(rainierData, 'card-carddefinitions')) || !fs.existsSync(path.join(rainierData, 'game-data'))) {
      if (log) log.warn('[party] match host skipped: rainier-data (card-carddefinitions + game-data) not found');
      return false;
    }
    try {
      await startInternalServer();
    } catch (err) {
      if (log) log.warn('[party] internal server failed on port ' + internalPort + ': ' + (err && err.message ? err.message : err));
      return false;
    }

    const dotnetExe = process.env.PTCGL_DOTNET || (process.env.DOTNET_ROOT
      ? path.join(process.env.DOTNET_ROOT, process.platform === 'win32' ? 'dotnet.exe' : 'dotnet')
      : 'dotnet');
    const dataDir = partyDataDir();
    try { fs.mkdirSync(dataDir, { recursive: true }); } catch { /* ignore */ }
    const env = Object.assign({}, process.env, {
      ASPNETCORE_URLS: `http://127.0.0.1:${partyPort}`,
      ASPNETCORE_ENVIRONMENT: 'Production',
      QUAXLY_PARTY_CONSOLE_URL: `ws://127.0.0.1:${internalPort}`,
      QUAXLY_PARTY_SERVER_SECRET: secret,
      QUAXLY_PARTY_DATA_DIR: dataDir,
      RAINIER_ASSEMBLY_PATH: managed,
      RAINIER_DATA_PATH: rainierData,
      Logging__File__Enabled: 'false',
      Logging__LogLevel__Microsoft: 'Warning'
    });
    if (log) log.info(`[party] starting Quaxly.Party match host on 127.0.0.1:${partyPort}`);
    try {
      child = spawn(dotnetExe, [dll], { env, cwd: partyDir, stdio: ['ignore', 'pipe', 'pipe'] });
    } catch (err) {
      if (log) log.warn('[party] failed to start dotnet: ' + (err && err.message ? err.message : err));
      child = null;
      return false;
    }
    let childExited = false;
    const forward = (stream, level) => {
      let pending = '';
      stream.on('data', (chunk) => {
        pending += chunk.toString('utf8');
        let idx;
        while ((idx = pending.indexOf('\n')) >= 0) {
          const line = pending.slice(0, idx).replace(/\r$/, '');
          pending = pending.slice(idx + 1);
          if (line && log) log[level]('[party] ' + line);
        }
      });
    };
    forward(child.stdout, 'info');
    forward(child.stderr, 'warn');
    child.on('exit', (code, signal) => {
      childExited = true;
      available = false;
      child = null;
      if (!stopping && log) log.warn(`[party] match host exited code=${code} signal=${signal || ''}`);
    });
    child.on('error', (err) => {
      childExited = true;
      available = false;
      if (log) log.warn('[party] match host error: ' + (err && err.message ? err.message : err));
    });

    // First start builds the card index; allow up to 90 seconds.
    const deadline = Date.now() + 90 * 1000;
    while (!stopping && Date.now() < deadline) {
      if (await probePartyStatus()) {
        available = true;
        if (log) log.info('[party] match host ready (friend battles and online matchmaking enabled)');
        return true;
      }
      if (childExited) break;
      await new Promise((resolve) => setTimeout(resolve, 500));
    }
    if (!available && log) log.warn('[party] match host did not become ready; continuing with built-in STOMP hub');
    return false;
  }

  function canProxy(reqUrl) {
    if (!available || stopping) return false;
    try {
      const url = new URL(reqUrl, 'http://localhost');
      return wsPaths.includes(url.pathname);
    } catch {
      return false;
    }
  }

  function attachProxy(server) {
    server.on('upgrade', (req, socket, head) => {
      if (!canProxy(req.url)) return;
      let url;
      try { url = new URL(req.url, 'http://localhost'); } catch { socket.destroy(); return; }
      const upstream = net.connect(partyPort, '127.0.0.1', () => {
        const lines = [];
        const raw = req.rawHeaders || [];
        for (let i = 0; i < raw.length; i += 2) {
          lines.push(raw[i] + ': ' + raw[i + 1]);
        }
        const target = '/connect' + (url.search || '');
        upstream.write('GET ' + target + ' HTTP/1.1\r\n' + lines.join('\r\n') + '\r\n\r\n');
        if (head && head.length) upstream.write(head);
        upstream.pipe(socket);
        socket.pipe(upstream);
      });
      const destroyBoth = () => {
        try { upstream.destroy(); } catch { /* ignore */ }
        try { socket.destroy(); } catch { /* ignore */ }
      };
      upstream.on('error', destroyBoth);
      socket.on('error', destroyBoth);
      upstream.on('close', () => { try { socket.destroy(); } catch { /* ignore */ } });
      socket.on('close', () => { try { upstream.destroy(); } catch { /* ignore */ } });
    });
  }

  async function stop() {
    stopping = true;
    available = false;
    if (consoleConn) {
      try { consoleConn.close(1000, 'shutdown'); } catch { /* ignore */ }
      consoleConn = null;
    }
    if (internalServer) {
      const s = internalServer;
      internalServer = null;
      await new Promise((resolve) => s.close(() => resolve()));
    }
    if (child) {
      const proc = child;
      child = null;
      try { proc.kill('SIGTERM'); } catch { /* ignore */ }
      await new Promise((resolve) => {
        const timer = setTimeout(() => {
          try { proc.kill('SIGKILL'); } catch { /* ignore */ }
          resolve();
        }, 3000);
        proc.once('exit', () => { clearTimeout(timer); resolve(); });
      });
    }
  }

  return {
    start,
    stop,
    attachProxy,
    canProxy,
    isAvailable: () => available,
    internalPort,
    partyPort
  };
}

module.exports = { createPartySidecar };

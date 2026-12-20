'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { createApp } = require('../src/app');
const { parseStompFrame, buildFrame } = require('../src/stomp');
const { DEFAULTS } = require('../src/config');
const { readTableStrings } = require('../src/flatbuffer-util');

function silentLog() {
  return { info() {}, warn() {}, error() {}, debug() {} };
}

async function startTestServer(overrides = {}) {
  const dataDir = overrides.dataDir || fs.mkdtempSync(path.join(os.tmpdir(), 'ptcgl-lan-test-'));
  // Avoid OS-assigned ports that Node's fetch (undici) blocks as bad ports (e.g. 6697).
  const net = require('net');
  const port = await new Promise((resolve) => {
    const srv = net.createServer();
    srv.listen(0, '127.0.0.1', () => {
      const p = srv.address().port;
      srv.close(() => resolve(p));
    });
  });
  const config = Object.assign({}, DEFAULTS, {
    bind: '127.0.0.1',
    port,
    publicUrl: '',
    discoveryEnabled: false,
    serverName: 'Test LAN',
    dataDir,
    upstreamCdn: ''
  }, overrides, { dataDir });
  const app = await createApp({ config, log: silentLog() });
  if (!overrides.dataDir) {
    const originalClose = app.close.bind(app);
    app.close = async () => {
      await originalClose();
      fs.rmSync(dataDir, { recursive: true, force: true });
    };
  }
  return app;
}

function wsConnect(url) {
  return new Promise((resolve, reject) => {
    const ws = new WebSocket(url);
    ws.binaryType = 'arraybuffer';
    const messages = [];
    const waiters = [];
    ws.addEventListener('message', (ev) => {
      const buf = Buffer.from(ev.data);
      messages.push(buf);
      while (waiters.length) {
        const w = waiters.shift();
        w(messages);
      }
    });
    ws.addEventListener('open', () => resolve({ ws, messages, nextMessage, waitFor, close }));
    ws.addEventListener('error', (err) => reject(err));

    function nextMessage(timeoutMs = 2000) {
      return new Promise((res, rej) => {
        if (messages.length) { res(messages.shift()); return; }
        const timer = setTimeout(() => rej(new Error('timeout waiting for message')), timeoutMs);
        waiters.push(() => { clearTimeout(timer); res(messages.shift()); });
      });
    }
    function waitFor() { return nextMessage(); }
    function close() {
      return new Promise((res) => {
        if (ws.readyState === 3) { res(); return; }
        ws.addEventListener('close', () => res());
        ws.close();
      });
    }
  });
}

test('services.json exposes LAN bases', async () => {
  const app = await startTestServer();
  try {
    const res = await fetch(app.url + '/services.json');
    assert.equal(res.status, 200);
    const body = await res.json();
    assert.equal(body.cdn, app.url + '/cdn/');
    assert.equal(body.api, app.url + '/api/');
    assert.equal(body.account, app.url + '/');
  } finally {
    await app.close();
  }
});

test('account login flow follows PartyConnector contract', async () => {
  const app = await startTestServer();
  try {
    const startRes = await fetch(app.url + '/api/game/login', { method: 'POST' });
    assert.equal(startRes.status, 200);
    const start = await startRes.json();
    assert.ok(start.requestId && start.pollSecret);
    assert.equal(start.loginUrl, '/login?requestId=' + encodeURIComponent(start.requestId));
    assert.equal(start.intervalSeconds, 1);
    assert.ok(Date.parse(start.expiresAt) > Date.now());

    // polling before approval -> 202
    let poll = await fetch(app.url + '/api/game/login/poll', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ requestId: start.requestId, pollSecret: start.pollSecret })
    });
    assert.equal(poll.status, 202);

    // login page is same-origin GET
    const page = await fetch(app.url + start.loginUrl + '&platform=windows');
    assert.equal(page.status, 200);
    const html = await page.text();
    assert.match(html, /requestId/);
    assert.ok(html.includes(start.requestId));

    // approve via form POST
    const approve = await fetch(app.url + '/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
      body: new URLSearchParams({ requestId: start.requestId, name: 'Ash' }).toString()
    });
    assert.equal(approve.status, 200);

    poll = await fetch(app.url + '/api/game/login/poll', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ requestId: start.requestId, pollSecret: start.pollSecret })
    });
    assert.equal(poll.status, 200);
    const { refreshToken } = await poll.json();
    assert.ok(refreshToken);

    // second poll -> 410
    poll = await fetch(app.url + '/api/game/login/poll', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ requestId: start.requestId, pollSecret: start.pollSecret })
    });
    assert.equal(poll.status, 410);

    // refresh -> access
    const tokenRes = await fetch(app.url + '/api/user/token', {
      method: 'POST', headers: { Authorization: 'Bearer ' + refreshToken }
    });
    assert.equal(tokenRes.status, 200);
    const token = await tokenRes.json();
    assert.ok(token.accessToken);
    assert.notEqual(token.accessToken, refreshToken);
    assert.ok(Date.parse(token.expiresAt) > Date.now());

    // profile
    const profRes = await fetch(app.url + '/api/user/profile', {
      headers: { Authorization: 'Bearer ' + token.accessToken }
    });
    assert.equal(profRes.status, 200);
    const profile = await profRes.json();
    assert.equal(profile.name, 'Ash');
    assert.match(profile.id, /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i);

    // revoke session -> 204, then refresh fails with UNAUTHENTICATED
    const del = await fetch(app.url + '/api/user/session', {
      method: 'DELETE', headers: { Authorization: 'Bearer ' + refreshToken }
    });
    assert.equal(del.status, 204);
    const after = await fetch(app.url + '/api/user/token', {
      method: 'POST', headers: { Authorization: 'Bearer ' + refreshToken }
    });
    assert.equal(after.status, 401);
    assert.equal((await after.json()).code, 'UNAUTHENTICATED');
  } finally {
    await app.close();
  }
});

test('routing returns same-origin api and ws endpoints', async () => {
  const app = await startTestServer();
  try {
    const res = await fetch(app.url + '/api/user/v1/external/routing/route', {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}'
    });
    assert.equal(res.status, 200);
    const route = await res.json();
    assert.equal(route.apiEndpoint, app.url + '/api/');
    assert.equal(route.socketEndpoint, app.wsUrl + '/ws');
    assert.equal(route.region, 'lan');
    assert.equal(route.serviceGroup, 'lan');
    assert.ok(route.host);
  } finally {
    await app.close();
  }
});

test('STOMP CONNECT/SUBSCRIBE/SEND broadcast over WebSocket', async () => {
  const app = await startTestServer();
  let a, b;
  try {
    a = await wsConnect(app.wsUrl + '/ws');
    b = await wsConnect(app.wsUrl + '/ws');

    a.ws.send('CONNECT\naccept-version:1.2\nhost:lan\n\n\0');
    const connected = (await a.nextMessage()).toString('utf8');
    assert.match(connected, /^CONNECTED\n/);
    assert.match(connected, /version:1\.2/);

    b.ws.send(buildFrame('CONNECT', { 'accept-version': '1.2' }, ''));
    const connectedB = (await b.nextMessage()).toString('utf8');
    assert.match(connectedB, /^CONNECTED\n/);

    a.ws.send(buildFrame('SUBSCRIBE', { id: 'sub-a', destination: '/topic/match/demo' }, ''));
    b.ws.send(buildFrame('SUBSCRIBE', { id: 'sub-b', destination: '/topic/match/demo' }, ''));
    // Give the server a moment to register subscriptions.
    await new Promise((r) => setTimeout(r, 100));

    const payload = Buffer.from([0x01, 0x02, 0x00, 0x03, 0xff]);
    a.ws.send(buildFrame('SEND', {
      destination: '/topic/match/demo', 'content-type': 'application/octet-stream',
      'content-length': String(payload.length)
    }, payload));

    const ma = parseStompFrame(await a.nextMessage());
    const mb = parseStompFrame(await b.nextMessage());
    assert.equal(ma.command, 'MESSAGE');
    assert.equal(mb.command, 'MESSAGE');
    assert.equal(ma.headers.destination, '/topic/match/demo');
    assert.equal(ma.headers.subscription, 'sub-a');
    assert.equal(mb.headers.subscription, 'sub-b');
    assert.deepEqual(ma.body, payload);
    assert.deepEqual(mb.body, payload);

    const debugRes = await fetch(app.url + '/api/lan/debug/stomp');
    const debug = await debugRes.json();
    assert.ok(debug.hub.clients >= 2);
    assert.ok(debug.recent.some((f) => f.dir === 'send' && f.destination === '/topic/match/demo'));
  } finally {
    if (a) await a.close();
    if (b) await b.close();
    await app.close();
  }
});

test('SDK token register/auth issue decodable JWTs', async () => {
  const app = await startTestServer();
  try {
    // Captured RegisterRequest FlatBuffers body: clientId, accessKey, deviceType, model, deviceId, version
    const registerBody = Buffer.from(
      'FAAAABAAHAAYABQAEwAMAAgABAAQAAAAGAAAACAAAABMAAAAAAAA/1AAAABcAAAABQAAAHI0NW0xAAAAKAAAAGQyZDE4YTlmMmU4M2Q0ODliZWE1MDQxNjRiZjdjOWZhMmU4MjZjM2EAAAAABwAAAFdpbmRvd3MACAAAAHBhcnR5YmFyAAAAACAAAABhYzI2MTYzNWNmN2Y0YmQ1OTBlYTdkMjJmZDE1MjY0NwAAAAA=',
      'base64'
    );
    const reg = await fetch(app.url + '/api/account/v1/external/token/register', {
      method: 'POST', headers: { Accept: 'application/octet-stream' }, body: registerBody
    });
    assert.equal(reg.status, 200);
    assert.match(reg.headers.get('content-type'), /application\/octet-stream/);
    const regFields = readTableStrings(Buffer.from(await reg.arrayBuffer()));
    const accessToken = regFields[0];
    const accountData = regFields[1];
    assert.ok(accessToken);
    assert.ok(accountData);
    const parts = accessToken.split('.');
    assert.equal(parts.length, 3);
    const claims = JSON.parse(Buffer.from(parts[1], 'base64url').toString('utf8'));
    assert.equal(claims.iid, 'ac261635cf7f4bd590ea7d22fd152647');
    assert.equal(claims.did, 'd2d18a9f2e83d489bea504164bf7c9fa2e826c3a');
    assert.equal(claims.cv, 'r45m1');
    assert.ok(Number(claims.exp) > Number(claims.iat));
    for (const k of ['sub', 'app', 'cc', 'exp', 'iat', 'iid', 'jti', 'psn', 'sn', 'iss', 'reg', 'xid']) {
      assert.equal(typeof claims[k], 'string', 'claim ' + k + ' should be a string');
    }

    const auth = await fetch(app.url + '/api/account/v1/external/token/auth', {
      method: 'POST',
      headers: { Accept: 'application/octet-stream', Authorization: 'Bearer ' + accessToken },
      body: Buffer.from([0])
    });
    assert.equal(auth.status, 200);
    assert.match(auth.headers.get('content-type'), /application\/octet-stream/);
    const authFields = readTableStrings(Buffer.from(await auth.arrayBuffer()));
    assert.ok(authFields[0] && authFields[0] !== accessToken);
    const claims2 = JSON.parse(Buffer.from(authFields[0].split('.')[1], 'base64url').toString('utf8'));
    assert.equal(claims2.iid, claims.iid);
    assert.equal(claims2.sub, claims.sub);
  } finally {
    await app.close();
  }
});

test('unknown API requests are captured to JSONL for Phase 2 protocol study', async () => {
  const app = await startTestServer();
  const fs = require('fs');
  const path = require('path');
  try {
    const res = await fetch(app.url + '/api/user/v1/capture-probe', {
      method: 'POST',
      headers: { 'Content-Type': 'application/octet-stream', Authorization: 'Bearer secret-token' },
      body: Buffer.from([0xde, 0xad, 0xbe, 0xef])
    });
    assert.equal(res.status, 404);
    assert.equal((await res.json()).code, 'NOT_IMPLEMENTED');

    const debug = await (await fetch(app.url + '/api/lan/debug/capture')).json();
    assert.equal(debug.enabled, true);
    assert.ok(debug.recent.some((e) => e.kind === 'http' && e.method === 'POST' && e.path.startsWith('/api/user/v1/capture-probe')));

    const file = path.join(debug.dir, 'http.jsonl');
    assert.ok(fs.existsSync(file));
    const entry = JSON.parse(fs.readFileSync(file, 'utf8').trim().split('\n').pop());
    assert.equal(entry.method, 'POST');
    assert.equal(entry.headers.authorization, '<redacted>');
    assert.equal(entry.bodyBytes, 4);
    assert.equal(entry.bodyPreviewBase64, Buffer.from([0xde, 0xad, 0xbe, 0xef]).toString('base64'));
  } finally {
    await app.close();
  }
});

test('STOMP parser handles binary bodies containing NUL bytes', () => {
  const payload = Buffer.from([0, 1, 2, 0, 255]);
  const frame = buildFrame('SEND', { destination: '/x', 'content-length': payload.length }, payload);
  const parsed = parseStompFrame(frame);
  assert.equal(parsed.command, 'SEND');
  assert.equal(parsed.headers.destination, '/x');
  assert.deepEqual(parsed.body, payload);
});

test('STOMP heartbeat gets a server-time HeartbeatPayload reply', async () => {
  const app = await startTestServer();
  let c;
  try {
    c = await wsConnect(app.wsUrl + '/ws');
    c.ws.send(buildFrame('CONNECT', { 'accept-version': '1.2' }, ''));
    await c.nextMessage();
    // Client sends pay:HeartbeatPayload with a 24-byte FlatBuffers body.
    c.ws.send(buildFrame('SEND', { pay: 'HeartbeatPayload', 'content-type': 'application/octet-stream', 'content-length': '24' }, Buffer.alloc(24)));
    const reply = await c.nextMessage();
    const parsed = parseStompFrame(reply);
    assert.equal(parsed.command, 'MESSAGE');
    assert.equal(parsed.headers.pay, 'HeartbeatPayload');
    assert.equal(parsed.headers['content-type'], 'application/octet-stream');
    assert.equal(parsed.body.length, 30);
    const root = parsed.body.readUInt32LE(0);
    const vtable = root - parsed.body.readInt32LE(root);
    const fieldOff = parsed.body.readUInt16LE(vtable + 4);
    const timeSent = parsed.body.readBigInt64LE(root + fieldOff);
    assert.ok(Number(timeSent) > Date.now() - 60000);
  } finally {
    if (c) await c.close();
    await app.close();
  }
});

test('ProposeDirectMatch gets a SignedMatchContext so cancel is possible', async () => {
  const app = await startTestServer();
  let c;
  try {
    c = await wsConnect(app.wsUrl + '/ws');
    c.ws.send(buildFrame('CONNECT', { 'accept-version': '1.2' }, ''));
    await c.nextMessage();
    c.ws.send(buildFrame('SEND', {
      pay: 'ProposeDirectMatch',
      'content-type': 'application/octet-stream',
      'content-length': '0'
    }, Buffer.alloc(0)));
    const reply = await c.nextMessage();
    const parsed = parseStompFrame(reply);
    assert.equal(parsed.command, 'MESSAGE');
    assert.equal(parsed.headers.pay, 'SignedMatchContext');
    const root = parsed.body.readUInt32LE(0);
    const vt = root - parsed.body.readInt32LE(root);
    const field0 = parsed.body.readUInt16LE(vt + 4);
    const strPos = root + field0 + parsed.body.readUInt32LE(root + field0);
    const len = parsed.body.readUInt32LE(strPos);
    const mmToken = parsed.body.subarray(strPos + 4, strPos + 4 + len).toString('utf8');
    assert.match(mmToken, /^lan-[0-9a-f]{16}$/);
    // CancelDirectMatch must be accepted without crashing or throwing.
    c.ws.send(buildFrame('SEND', {
      pay: 'CancelDirectMatch',
      'content-type': 'application/octet-stream',
      'content-length': '0'
    }, Buffer.alloc(0)));
    c.ws.send(buildFrame('SEND', {
      pay: 'HeartbeatPayload',
      'content-type': 'application/octet-stream',
      'content-length': '24'
    }, Buffer.alloc(24)));
    const hbReply = await c.nextMessage();
    assert.equal(parseStompFrame(hbReply).headers.pay, 'HeartbeatPayload');
  } finally {
    if (c) await c.close();
    await app.close();
  }
});

test('registered accounts and sessions persist across server restarts', async () => {
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'ptcgl-lan-persist-'));
  try {
    let app = await startTestServer({ dataDir });
    const start = await (await fetch(app.url + '/api/game/login', { method: 'POST' })).json();
    const reg = await fetch(app.url + '/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
      body: new URLSearchParams({
        requestId: start.requestId, mode: 'register', username: 'Ash', password: 'pikachu10', displayName: '小智'
      }).toString()
    });
    assert.equal(reg.status, 200);
    const poll = await fetch(app.url + '/api/game/login/poll', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ requestId: start.requestId, pollSecret: start.pollSecret })
    });
    const { refreshToken } = await poll.json();
    const token = await (await fetch(app.url + '/api/user/token', {
      method: 'POST', headers: { Authorization: 'Bearer ' + refreshToken }
    })).json();
    const profile = await (await fetch(app.url + '/api/user/profile', {
      headers: { Authorization: 'Bearer ' + token.accessToken }
    })).json();
    assert.equal(profile.name, '小智');
    await app.close();

    app = await startTestServer({ dataDir });
    try {
      // Existing access/refresh sessions survive restart.
      const prof2 = await fetch(app.url + '/api/user/profile', {
        headers: { Authorization: 'Bearer ' + token.accessToken }
      });
      assert.equal(prof2.status, 200);
      assert.equal((await prof2.json()).id, profile.id);

      // Duplicate registration rejected; correct password logs into the same account.
      const start2 = await (await fetch(app.url + '/api/game/login', { method: 'POST' })).json();
      const dup = await fetch(app.url + '/login', {
        method: 'POST',
        headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
        body: new URLSearchParams({
          requestId: start2.requestId, mode: 'register', username: 'ash', password: 'other'
        }).toString()
      });
      assert.equal(dup.status, 400);

      const login = await fetch(app.url + '/login', {
        method: 'POST',
        headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
        body: new URLSearchParams({
          requestId: start2.requestId, mode: 'login', username: 'Ash', password: 'pikachu10'
        }).toString()
      });
      assert.equal(login.status, 200);
      const poll2 = await fetch(app.url + '/api/game/login/poll', {
        method: 'POST', headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ requestId: start2.requestId, pollSecret: start2.pollSecret })
      });
      assert.equal(poll2.status, 200);
      const refresh2 = (await poll2.json()).refreshToken;
      const token2 = await (await fetch(app.url + '/api/user/token', {
        method: 'POST', headers: { Authorization: 'Bearer ' + refresh2 }
      })).json();
      const prof3 = await (await fetch(app.url + '/api/user/profile', {
        headers: { Authorization: 'Bearer ' + token2.accessToken }
      })).json();
      assert.equal(prof3.id, profile.id);
      assert.equal(prof3.name, '小智');
    } finally {
      await app.close();
    }
  } finally {
    fs.rmSync(dataDir, { recursive: true, force: true });
  }
});

test('player profile/collections persist per account across restarts', async () => {
  const { PlayerStore } = require('../src/player-store');
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'ptcgl-lan-player-'));
  try {
    const ps1 = new PlayerStore({ dataDir });
    const owner = '11111111-2222-4333-8444-555555555555';
    const created = ps1.createCollection(owner, {
      name: 'My Deck',
      items: [{ hi: 1234567890123456789n, lo: -987654321098765432n, count: 4 }],
      metadata: '{"deck":true}'
    });
    ps1.updateCollection(owner, { collectionId: created.id, name: 'My Deck 2', items: created.items, metadata: '{"deck":true}' });
    ps1.setUserData(owner, 'user-avatar-settings', Buffer.from('{"outfit":"x"}'));

    const ps2 = new PlayerStore({ dataDir });
    const loaded = ps2.getCollection(owner, created.id);
    assert.ok(loaded);
    assert.equal(loaded.name, 'My Deck 2');
    assert.equal(loaded.version, 2);
    assert.equal(loaded.items[0].hi, 1234567890123456789n);
    assert.equal(loaded.items[0].lo, -987654321098765432n);
    assert.equal(loaded.items[0].count, 4);
    assert.equal(ps2.getUserData(owner, 'user-avatar-settings').data.toString(), '{"outfit":"x"}');
    // Different account does not see the first account's data.
    assert.equal(ps2.listCollections('99999999-2222-4333-8444-555555555555').length, 0);
  } finally {
    fs.rmSync(dataDir, { recursive: true, force: true });
  }
});

async function registerAndGetAccessToken(app, username, displayName = username) {
  const start = await (await fetch(app.url + '/api/game/login', { method: 'POST' })).json();
  const reg = await fetch(app.url + '/login', {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
    body: new URLSearchParams({
      requestId: start.requestId, mode: 'register', username, password: 'secret123', displayName
    }).toString()
  });
  assert.equal(reg.status, 200);
  const poll = await fetch(app.url + '/api/game/login/poll', {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ requestId: start.requestId, pollSecret: start.pollSecret })
  });
  const refreshToken = (await poll.json()).refreshToken;
  const tokenRes = await fetch(app.url + '/api/user/token', {
    method: 'POST', headers: { Authorization: 'Bearer ' + refreshToken }
  });
  return (await tokenRes.json()).accessToken;
}

function encodeQueryRequest(queryId, context) {
  const { FlatBufferBuilder } = require('../src/flatbuffer-builder');
  const b = new FlatBufferBuilder(512);
  const contextOff = context ? b.createByteVector(Buffer.from(JSON.stringify(context), 'utf8')) : 0;
  const queryOff = b.createString(queryId);
  b.startObject(2);
  b.addFieldOffset(0, queryOff);
  if (contextOff) b.addFieldOffset(1, contextOff);
  return b.finish(b.endObject());
}

async function gameserverQuery(app, accessToken, queryId, context) {
  const res = await fetch(app.url + '/api/gameserver/v1/external/query', {
    method: 'POST',
    headers: {
      'Content-Type': 'application/octet-stream',
      Authorization: 'Bearer ' + accessToken
    },
    body: encodeQueryRequest(queryId, context)
  });
  assert.equal(res.status, 200);
  const body = await res.json();
  return JSON.parse(Buffer.from(body.result, 'base64').toString('utf8'));
}

test('standard accounts start fresh while hanlu1215 is a maxed super account', async () => {
  const { ensureSeedData } = require('../src/seed-data');
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'ptcgl-lan-accounts-'));
  ensureSeedData({ dataDir }, silentLog());
  const app = await startTestServer({ dataDir });
  try {
    const superToken = await registerAndGetAccessToken(app, 'hanlu1215');
    const freshToken = await registerAndGetAccessToken(app, 'SYSU_LYC', 'SYSU_LYC');

    const superWallet = await (await fetch(app.url + '/api/commerce/v1/external/wallet/get', {
      method: 'POST',
      headers: { 'Content-Type': 'application/octet-stream', Authorization: 'Bearer ' + superToken },
      body: Buffer.alloc(0)
    })).json();
    const superCurrency = Object.fromEntries(superWallet.currencyStacks.map((c) => [c.name, c.quantity]));
    assert.ok(superCurrency.SoftCurrency > 0);
    assert.ok(superCurrency.HardCurrency > 0);

    const freshWallet = await (await fetch(app.url + '/api/commerce/v1/external/wallet/get', {
      method: 'POST',
      headers: { 'Content-Type': 'application/octet-stream', Authorization: 'Bearer ' + freshToken },
      body: Buffer.alloc(0)
    })).json();
    for (const c of freshWallet.currencyStacks) assert.equal(c.quantity, 0, c.name);

    const superPrestige = await gameserverQuery(app, superToken, 'prestige-setup-get-info');
    assert.equal(superPrestige.CurrentPrestigeTier, 9);
    assert.equal(superPrestige.CurrentLevel, 100);
    const freshPrestige = await gameserverQuery(app, freshToken, 'prestige-setup-get-info');
    assert.equal(freshPrestige.CurrentPrestigeTier, 0);
    assert.equal(freshPrestige.CurrentLevel, 1);
    assert.equal(freshPrestige.TotalExperience, 0);

    const superRanked = await gameserverQuery(app, superToken, 'season-rank-get-season-rank-info');
    assert.equal(superRanked.exp, 640);
    assert.equal(superRanked.wins, 14);
    const freshRanked = await gameserverQuery(app, freshToken, 'season-rank-get-season-rank-info');
    assert.equal(freshRanked.exp, 0);
    assert.equal(freshRanked.wins, 0);
    assert.equal(freshRanked.losses, 0);
    assert.equal(freshRanked.seasonMatches, 0);
    assert.equal(freshRanked.competitiveEloDefault, 1500);

    const superPass = await gameserverQuery(app, superToken, 'get-expansion-challenge-profile');
    assert.equal(superPass.profileData.currentLevel, 100);
    const freshPass = await gameserverQuery(app, freshToken, 'get-expansion-challenge-profile');
    assert.equal(freshPass.profileData.currentLevel, 1);
    assert.equal(freshPass.profileData.expansionChallengeTotalXP, 0);
    // Non-empty so the seasonal starter gift popup never appears for new accounts.
    assert.ok(freshPass.profileData.tierProgressByExpansionId['me6-expansionchallenge_0.0'].claimedStarterGiftId);

    // All cards and avatar / deck customization items are unlocked in the inventory.
    const invRes = await fetch(app.url + '/api/commerce/v1/external/inventory/get', {
      method: 'POST',
      headers: { 'Content-Type': 'application/octet-stream', Authorization: 'Bearer ' + freshToken },
      body: Buffer.alloc(0)
    });
    assert.equal(invRes.status, 200);
    const invText = await invRes.text();
    assert.ok(invText.length > 500000, 'inventory includes all cards and cosmetics');
    assert.ok(invText.includes('"hi":4902876612377640436'), 'avatar eyes item present');
    assert.ok(invText.includes('"lo":-2155897904507974481'), 'avatar eyes lo present');
    const freshInv = JSON.parse(invText);
    assert.ok(freshInv.items.length > 20000);
    assert.ok(freshInv.items.some((it) => it.count === 4));
    assert.ok(freshInv.version > 0);
    // Booster / battle-box items must not be included: missing booster-master-* config
    // documents would stall the client main-menu loading screen.
    const { countedGuid } = require('../src/starter-content');
    const masterBooster = countedGuid('eeced0c9-7d31-44c5-86d3-63480bd30529', 1);
    assert.ok(!freshInv.items.some((it) => String(it.hi) === masterBooster.hi.toString() && String(it.lo) === masterBooster.lo.toString()));
  } finally {
    await app.close();
    fs.rmSync(dataDir, { recursive: true, force: true });
  }
});

test('legacy standard player data is reset once while super data is kept', async () => {
  const { PlayerStore, POLICY_VERSION } = require('../src/player-store');
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'ptcgl-lan-policy-'));
  const superOwner = 'aaaaaaaa-1111-4222-8333-444444444444';
  const freshOwner = 'bbbbbbbb-1111-4222-8333-444444444444';
  try {
    fs.mkdirSync(path.join(dataDir, 'players'), { recursive: true });
    const legacy = (owner) => JSON.stringify({
      owner,
      profiles: { player: { key: 'player', data: JSON.stringify({ ftueCheckpoint: 16, activeDeckIDs: {} }), version: 1 } },
      userData: {},
      collections: { old: { id: 'old', name: 'old deck', items: [], metadata: '', version: 1 } },
      starterDecksGranted: [],
      starterOutfitsGranted: true,
      ranked: { season: 55, exp: 640, highestExp: 640, wins: 14, losses: 6, seasonMatches: 20, competitiveElo: {} }
    });
    fs.writeFileSync(path.join(dataDir, 'players', superOwner + '.json'), legacy(superOwner));
    fs.writeFileSync(path.join(dataDir, 'players', freshOwner + '.json'), legacy(freshOwner));

    const isSuperAccount = (owner) => owner === superOwner;
    const ps = new PlayerStore({ dataDir, isSuperAccount });
    const freshPlayer = ps.load(freshOwner);
    assert.equal(freshPlayer.policyVersion, POLICY_VERSION);
    assert.equal(ps.listCollections(freshOwner).length, 0);
    assert.equal(freshPlayer.starterOutfitsGranted, false);
    assert.equal(ps.getRankedStats(freshOwner).exp, 0);
    assert.equal(ps.getRankedStats(freshOwner).wins, 0);
    const reloadedFresh = new PlayerStore({ dataDir, isSuperAccount }).load(freshOwner);
    assert.equal(reloadedFresh.policyVersion, POLICY_VERSION);
    assert.equal(new PlayerStore({ dataDir, isSuperAccount }).listCollections(freshOwner).length, 0);

    const superPlayer = ps.load(superOwner);
    assert.equal(superPlayer.policyVersion, POLICY_VERSION);
    assert.equal(ps.listCollections(superOwner).length, 1);
    assert.equal(superPlayer.starterOutfitsGranted, true);
    assert.equal(ps.getRankedStats(superOwner).exp, 640);
    assert.equal(ps.getRankedStats(superOwner).wins, 14);
  } finally {
    fs.rmSync(dataDir, { recursive: true, force: true });
  }
});

test('active deck selection persists across requests and restart', async () => {
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'ptcgl-lan-deck-'));
  try {
    let app = await startTestServer({ dataDir });
    const token = await registerAndGetAccessToken(app, 'DeckUser', 'DeckUser');
    const deckId = '12345678-1234-4234-8234-123456789abc';
    const set = await gameserverQuery(app, token, 'player-setup-set-active-deck', {
      gameModeForDeck: 2, deckToSetActive: deckId
    });
    assert.equal(set.activeDeckIDs.Standard, deckId);
    assert.equal(set.activeDeckIDs.Expanded, undefined);

    const profileRes = await fetch(app.url + '/api/user/v1/external/profile/get', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: 'Bearer ' + token },
      body: JSON.stringify({ keys: ['player'] })
    });
    assert.equal(profileRes.status, 200);
    const profileJson = await profileRes.json();
    const playerData = JSON.parse(profileJson.profile[0].data);
    assert.equal(playerData.activeDeckIDs.Standard, deckId);

    const unset = await gameserverQuery(app, token, 'player-unset-active-deck', { gameModeForDeck: 0 });
    assert.deepEqual(unset.activeDeckIDs, {});
    const setAll = await gameserverQuery(app, token, 'player-setup-set-active-deck', {
      gameModeForDeck: 0, deckToSetActive: deckId
    });
    assert.equal(setAll.activeDeckIDs.Standard, deckId);
    assert.equal(setAll.activeDeckIDs.Expanded, deckId);
    assert.equal(setAll.activeDeckIDs.TrainerTrials, deckId);
    assert.equal(setAll.activeDeckIDs.BuildAndBattle, deckId);
    await app.close();

    // Restart against the same data directory.
    app = await startTestServer({ dataDir });
    const profileAgain = await (await fetch(app.url + '/api/user/v1/external/profile/get', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: 'Bearer ' + token },
      body: JSON.stringify({ keys: ['player'] })
    })).json();
    assert.equal(JSON.parse(profileAgain.profile[0].data).activeDeckIDs.Standard, deckId);
    await app.close();
  } finally {
    fs.rmSync(dataDir, { recursive: true, force: true });
  }
});

test('starter decks, starter outfits and ranked stats are granted and persisted', async () => {
  const { PlayerStore } = require('../src/player-store');
  const { loadStarterDecks, buildStarterOutfits } = require('../src/starter-content');
  const decks = loadStarterDecks();
  assert.equal(decks.length, 6);
  for (const d of decks) {
    assert.equal(d.items.reduce((n, it) => n + it.count, 0), 60);
  }
  const avatarKeys = [
    'avatar_m_003-002', 'eyes_m_001-008', 'hair_m_007-001', 'upper_m_001-015', 'lower_m_003-005', 'shoe_m_004-005',
    'avatar_f_004-002', 'eyes_f_001-001', 'hair_f_007-001', 'upper_f_001-007', 'lower_f_013-010', 'shoe_f_010-006'
  ];
  const compendium = Object.fromEntries(avatarKeys.map((k, i) => [k, `00000000-0000-4000-8000-${String(i + 1).padStart(12, '0')}`]));
  const outfits = buildStarterOutfits(compendium);
  assert.equal(outfits.length, 2);
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'ptcgl-lan-starter-'));
  try {
    const owner = '22222222-3333-4444-8555-666666666666';
    const ps1 = new PlayerStore({ dataDir });
    ps1.ensureStarterContent(owner, decks, outfits);
    ps1.ensureStarterContent(owner, decks, outfits);
    const list = ps1.listCollections(owner);
    assert.equal(list.length, 8);
    for (const name of ['多龙巴鲁托ex', '沙奈朵ex', '猛雷鼓ex', 'outfit Male', 'outfit Female']) {
      assert.ok(list.some((c) => c.name === name), name);
    }
    const ranked = ps1.getRankedStats(owner);
    assert.equal(ranked.competitiveEloDefault, 1500);
    assert.equal(ranked.exp, 0);
    assert.equal(ranked.wins, 0);
    assert.equal(ranked.losses, 0);
    const ps2 = new PlayerStore({ dataDir });
    assert.equal(ps2.listCollections(owner).length, 8);
    assert.equal(ps2.getRankedStats(owner).exp, ranked.exp);
    const male = ps2.getCollection(owner, '00000000-0000-4000-8000-000000000003');
    assert.equal(male.items.length, 6, 'starter outfit keeps all 6 avatar parts (incl. eyes)');
    assert.equal(male.serverAuthoritativeMetadata, '{}');
  } finally {
    fs.rmSync(dataDir, { recursive: true, force: true });
  }
});

test('legacy corrupted outfit collections are repaired once and empty client saves are ignored', async () => {
  const { PlayerStore } = require('../src/player-store');
  const { loadStarterDecks, buildStarterOutfits } = require('../src/starter-content');
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'ptcgl-lan-outfit-'));
  try {
    const avatarKeys = [
      'avatar_m_003-002', 'eyes_m_001-008', 'hair_m_007-001', 'upper_m_001-015', 'lower_m_003-005', 'shoe_m_004-005',
      'avatar_f_004-002', 'eyes_f_001-001', 'hair_f_007-001', 'upper_f_001-007', 'lower_f_013-010', 'shoe_f_010-006'
    ];
    const compendium = Object.fromEntries(avatarKeys.map((k, i) => [k, '00000000-0000-4000-8000-' + String(i + 1).padStart(12, '0')]));
    const outfits = buildStarterOutfits(compendium);
    const decks = loadStarterDecks();
    const owner = '33333333-4444-4555-8666-777777777777';
    fs.mkdirSync(path.join(dataDir, 'players'), { recursive: true });
    const oldId = 'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee';
    const legacy = {
      owner, policyVersion: 2, starterOutfitsGranted: true, starterOutfitsVersion: 0,
      profiles: {}, userData: {}, starterDecksGranted: [],
      collections: {
        [oldId]: {
          id: oldId, name: 'outfit Male', items: [],
          metadata: JSON.stringify({ tag: 'outfit', version: 4, look: 0, animIntro: 'none', animVictory: 'none', catchphraseIntro: 'none', catchphraseVictory: 'none' }),
          serverAuthoritativeMetadata: '', version: 12
        }
      }
    };
    fs.writeFileSync(path.join(dataDir, 'players', owner + '.json'), JSON.stringify(legacy));
    const ps = new PlayerStore({ dataDir });
    ps.ensureStarterContent(owner, decks, outfits);
    assert.equal(ps.getCollection(owner, oldId), null);
    const male = ps.getCollection(owner, '00000000-0000-4000-8000-000000000003');
    assert.ok(male);
    assert.equal(male.items.length, 6);
    assert.equal(ps.load(owner).starterOutfitsVersion, 2);
    // Client bug saving an empty outfit collection must not wipe the outfit.
    const ignored = ps.updateCollection(owner, { collectionId: male.id, name: 'outfit Male', items: [], metadata: male.metadata });
    assert.equal(ignored.items.length, 6);
    assert.equal(ps.getCollection(owner, male.id).items.length, 6);
  } finally {
    fs.rmSync(dataDir, { recursive: true, force: true });
  }
});

test('account management requires superuser admin login and protects all mutations', async () => {
  const app = await startTestServer({ adminPassword: 'test-admin-secret-123' });
  try {
    const created = app.store.createUser('alice', 'alice-original', 'Alice');
    assert.equal(created.ok, true);
    const aliceId = created.user.id;

    // Unauthenticated page access redirects to admin login with a safe next URL.
    let res = await fetch(app.url + '/accounts?requestId=req123', { redirect: 'manual' });
    assert.equal(res.status, 302);
    assert.match(res.headers.get('location'), /^\/admin\/login\?next=/);
    assert.ok(decodeURIComponent(res.headers.get('location')).includes('/accounts?requestId=req123'));

    // Every account mutation must be rejected without an admin session.
    const postForm = (path, fields, headers = {}) => fetch(app.url + path, {
      method: 'POST',
      headers: Object.assign({ 'Content-Type': 'application/x-www-form-urlencoded' }, headers),
      body: new URLSearchParams(fields).toString(),
      redirect: 'manual'
    });

    res = await postForm('/accounts/password', { userId: aliceId, password: 'hacked-password' });
    assert.equal(res.status, 401);
    assert.equal(app.store.authenticate('alice', 'hacked-password').error, 'bad_credentials');
    assert.equal(app.store.authenticate('alice', 'alice-original').ok, true);

    res = await postForm('/accounts/update', { userId: aliceId, username: 'hacked', displayName: 'Hacked' });
    assert.equal(res.status, 401);
    assert.equal(app.store.findUserById(aliceId).username, 'alice');

    res = await postForm('/accounts/register', { username: 'intruder', password: 'intruder-pass' });
    assert.equal(res.status, 401);
    assert.equal(app.store.findUserByUsername('intruder'), null);

    // Admin login page is public, but wrong credentials are rejected without a session cookie.
    res = await fetch(app.url + '/admin/login?next=' + encodeURIComponent('/accounts?requestId=req123'));
    assert.equal(res.status, 200);
    assert.match(await res.text(), /超级管理员登录/);

    res = await postForm('/admin/login', { username: 'admin', password: 'wrong-password', next: '/accounts' });
    assert.equal(res.status, 401);
    assert.equal(res.headers.get('set-cookie'), null);
    assert.match(await res.text(), /管理员用户名或密码不正确/);

    // Correct admin credentials create an HttpOnly SameSite=Strict session cookie.
    res = await postForm('/admin/login', { username: 'admin', password: 'test-admin-secret-123', next: '/accounts?requestId=req123' });
    assert.equal(res.status, 302);
    assert.equal(res.headers.get('location'), '/accounts?requestId=req123');
    const setCookie = res.headers.get('set-cookie') || '';
    assert.match(setCookie, /^ptcgl_admin_session=/);
    assert.match(setCookie, /HttpOnly/);
    assert.match(setCookie, /SameSite=Strict/);
    const cookie = setCookie.split(';')[0];

    // Authenticated admin can view and mutate accounts.
    res = await fetch(app.url + '/accounts?requestId=req123', { headers: { Cookie: cookie } });
    assert.equal(res.status, 200);
    const page = await res.text();
    assert.ok(page.includes('alice'));
    assert.ok(page.includes('已登录管理员：admin'));
    assert.ok(page.includes('退出管理员登录'));

    res = await postForm('/accounts/password', { userId: aliceId, password: 'new-admin-set-password' }, { Cookie: cookie });
    assert.equal(res.status, 200);
    assert.equal(app.store.authenticate('alice', 'new-admin-set-password').ok, true);
    assert.equal(app.store.authenticate('alice', 'alice-original').error, 'bad_credentials');

    res = await postForm('/accounts/update', { userId: aliceId, username: 'alice2', displayName: 'Alice Two' }, { Cookie: cookie });
    assert.equal(res.status, 200);
    assert.equal(app.store.findUserById(aliceId).username, 'alice2');

    res = await postForm('/accounts/register', { username: 'bob', password: 'bob-password' }, { Cookie: cookie });
    assert.equal(res.status, 200);
    assert.ok(app.store.findUserByUsername('bob'));

    // Logout destroys the session; the old cookie can no longer access admin pages.
    res = await postForm('/admin/logout', {}, { Cookie: cookie });
    assert.equal(res.status, 302);
    assert.equal(res.headers.get('location'), '/admin/login');
    assert.match(res.headers.get('set-cookie') || '', /Max-Age=0/);

    res = await fetch(app.url + '/accounts', { headers: { Cookie: cookie }, redirect: 'manual' });
    assert.equal(res.status, 302);
    res = await postForm('/accounts/password', { userId: aliceId, password: 'after-logout' }, { Cookie: cookie });
    assert.equal(res.status, 401);
    assert.equal(app.store.authenticate('alice', 'after-logout').error, 'bad_credentials');
  } finally {
    await app.close();
  }
});

test('admin credentials can be configured through compose environment variables', async () => {
  const { loadConfig } = require('../src/config');
  const cfg = loadConfig({
    configPath: path.join(os.tmpdir(), 'ptcgl-missing-config-' + Date.now() + '.json'),
    env: {
      PTCGL_LAN_ADMIN_USERNAME: 'compose-admin',
      PTCGL_LAN_ADMIN_PASSWORD: 'compose-secret-789'
    }
  });
  assert.equal(cfg.adminUsername, 'compose-admin');
  assert.equal(cfg.adminPassword, 'compose-secret-789');

  const app = await startTestServer({ adminUsername: 'compose-admin', adminPassword: 'compose-secret-789' });
  try {
    const postForm = (path, fields, headers = {}) => fetch(app.url + path, {
      method: 'POST',
      headers: Object.assign({ 'Content-Type': 'application/x-www-form-urlencoded' }, headers),
      body: new URLSearchParams(fields).toString(),
      redirect: 'manual'
    });

    // Old default username must not work when overridden.
    let res = await postForm('/admin/login', { username: 'admin', password: 'compose-secret-789', next: '/accounts' });
    assert.equal(res.status, 401);
    // Old seed password must not work with the overridden username.
    res = await postForm('/admin/login', { username: 'compose-admin', password: 'wrong-password', next: '/accounts' });
    assert.equal(res.status, 401);

    res = await postForm('/admin/login', { username: 'compose-admin', password: 'compose-secret-789', next: '/accounts' });
    assert.equal(res.status, 302);
    assert.equal(res.headers.get('location'), '/accounts');
    const cookie = (res.headers.get('set-cookie') || '').split(';')[0];
    assert.match(cookie, /^ptcgl_admin_session=/);

    res = await fetch(app.url + '/accounts', { headers: { Cookie: cookie } });
    assert.equal(res.status, 200);
    assert.ok((await res.text()).includes('已登录管理员：compose-admin'));

    res = await postForm('/admin/logout', {}, { Cookie: cookie });
    assert.equal(res.status, 302);
  } finally {
    await app.close();
  }
});

test('GameSettings is generated locally with LAN contentpath (offline-safe)', async () => {
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'ptcgl-gamesettings-'));
  try {
    const app = await startTestServer({ dataDir, upstreamCdn: '' });
    const res = await fetch(app.url + '/cdn/rainier/GameSettings/1.45.1/GameSettings.json');
    assert.equal(res.status, 200);
    const body = await res.json();
    assert.equal(body.data.contentpath, app.url + '/cdn/rainier/Content/StandaloneWindows64/1.45.1/');
    assert.equal(body.data.windowsplayer_contentpath, app.url + '/cdn/rainier/Content/StandaloneWindows64/1.45.1/');
    assert.equal(body.data['localization-load-method'], 'gzip');
    await app.close();
  } finally {
    fs.rmSync(dataDir, { recursive: true, force: true });
  }
});

test('test-deck AI selects random strong 60-card decks', async () => {
  const { ensureSeedData } = require('../src/seed-data');
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'ptcgl-lan-aidecks-'));
  ensureSeedData({ dataDir }, silentLog());
  const app = await startTestServer({ dataDir });
  try {
    const token = await registerAndGetAccessToken(app, 'ai_random_tester');
    const deckNames = new Set();
    let sawMe6Deck = false;
    for (let i = 0; i < 200; i++) {
      const res = await gameserverQuery(app, token, 'offline-get-ai-customizations', { gameMode: 2 });
      assert.equal(res.error, 0);
      const info = res.customization.deckInfo;
      assert.ok(info && info.cards && typeof info.cards === 'object');
      const total = Object.values(info.cards).reduce((sum, n) => sum + Number(n), 0);
      assert.equal(total, 60, `deck ${info.deckName} should have 60 cards`);
      assert.ok(info.deckName && info.deckName !== 'lan_ai_deck');
      deckNames.add(info.deckName);
      if (/^bp_me6_/.test(info.deckName)) sawMe6Deck = true;
    }
    assert.ok(deckNames.size >= 5, `expected randomized AI decks, got ${deckNames.size}: ${[...deckNames].join(', ')}`);
    assert.ok(sawMe6Deck, 'expected current ME6 strong deck in AI pool selection');
  } finally {
    await app.close();
    fs.rmSync(dataDir, { recursive: true, force: true });
  }
});

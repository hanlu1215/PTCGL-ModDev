'use strict';

const test = require('node:test');
const assert = require('node:assert/strict');
const { createApp } = require('../src/app');
const { parseStompFrame, buildFrame } = require('../src/stomp');
const { DEFAULTS } = require('../src/config');

function silentLog() {
  return { info() {}, warn() {}, error() {}, debug() {} };
}

async function startTestServer() {
  const config = Object.assign({}, DEFAULTS, {
    bind: '127.0.0.1',
    port: 0,
    publicUrl: '',
    discoveryEnabled: false,
    serverName: 'Test LAN'
  });
  return createApp({ config, log: silentLog() });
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
    assert.match(profile.id, /^u_/);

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

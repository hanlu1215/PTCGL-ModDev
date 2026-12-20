'use strict';

const http = require('http');
const https = require('https');
const fs = require('fs');
const { Store } = require('./store');
const { createLogger } = require('./logger');
const { finalizeConfig } = require('./config');
const { createAccountHandler } = require('./account');
const { createServicesHandler } = require('./services');
const { createContentHandler } = require('./content');
const { createStompHub } = require('./stomp');
const { createCapture } = require('./capture');
const { createSdkAuth } = require('./sdk-auth');
const { SocialStore } = require('./social-store');
const { createLanDiscovery, listLocalIPv4 } = require('./lan');
const { createPartySidecar } = require('./party-sidecar');
const { sendJson } = require('./http-util');

async function createApp(options = {}) {
  const log = options.log || createLogger();
  const rawConfig = Object.assign({}, options.config || {});
  const explicitPublicUrl = String(rawConfig.publicUrl || '').replace(/\/+$/, '');
  const config = finalizeConfig(rawConfig, rawConfig.port);
  const store = options.store || new Store({ dataDir: config.dataDir, log });
  const social = options.social || new SocialStore({ dataDir: config.dataDir, store, log });
  const capture = createCapture(config, log);
  const sdkAuth = createSdkAuth(store, config, log, capture);
  const hub = createStompHub(config, log, capture, { store, social });
  const partySidecar = createPartySidecar({ config, store, social, log });

  let server;
  if (config.useTls) {
    server = https.createServer({
      cert: fs.readFileSync(config.tls.certFile),
      key: fs.readFileSync(config.tls.keyFile)
    });
  } else {
    server = http.createServer();
  }
  hub.attach(server, { shouldHandle: (req) => !partySidecar.canProxy(req.url) });
  partySidecar.attachProxy(server);

  const handleAccount = createAccountHandler(store, config, log);
  const handleContent = createContentHandler(config, log);
  const handleServices = createServicesHandler(store, config, log, capture, sdkAuth, social, partySidecar);

  server.on('request', async (req, res) => {
    try {
      const url = new URL(req.url, 'http://localhost');
      if (await handleAccount(req, res, url)) return;
      if (await handleContent.handle(req, res, url)) return;
      if (url.pathname === '/api/lan/debug/stomp' && req.method === 'GET') {
        sendJson(res, 200, { hub: hub.stats(), recent: hub.recent(), captureDir: capture.dir, captureEnabled: capture.enabled });
        return;
      }
      if (url.pathname === '/api/lan/debug/capture' && req.method === 'GET') {
        sendJson(res, 200, { dir: capture.dir, enabled: capture.enabled, recent: capture.recent() });
        return;
      }
      if (url.pathname === '/api/lan/debug/party' && req.method === 'GET') {
        sendJson(res, 200, {
          available: partySidecar.isAvailable(),
          partyPort: partySidecar.partyPort,
          internalPort: partySidecar.internalPort,
          managedDir: config.managedDir || '',
          rainierDataDir: config.rainierDataDir || ''
        });
        return;
      }
      if (await handleServices(req, res, url)) return;
      sendJson(res, 404, { code: 'NOT_FOUND', message: req.method + ' ' + url.pathname });
    } catch (err) {
      log.error(`request error: ${err && err.stack ? err.stack : err}`);
      if (!res.headersSent) sendJson(res, 500, { code: 'INTERNAL_ERROR', message: String(err && err.message || err) });
      else res.end();
    }
  });

  await partySidecar.start();

  const requestedPort = config.port;
  await new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(requestedPort, config.bind, () => {
      server.removeListener('error', reject);
      resolve();
    });
  });
  const port = server.address().port;
  if (!explicitPublicUrl) {
    const host = (config.bind === '0.0.0.0' || config.bind === '::') ? (listLocalIPv4()[0] || '127.0.0.1') : config.bind;
    config.publicUrl = (config.useTls ? 'https' : 'http') + '://' + host + ':' + port;
    config.wsPublicUrl = config.publicUrl.replace(/^http/, 'ws');
  }

  const discovery = createLanDiscovery(config, log);
  if (config.discoveryEnabled && port > 0) discovery.start();

  return {
    config,
    store,
    hub,
    server,
    port,
    url: config.publicUrl,
    wsUrl: config.wsPublicUrl,
    capture,
    partySidecar,
    async close() {
      discovery.stop();
      await partySidecar.stop();
      await new Promise((resolve) => server.close(() => resolve()));
      // Close leftover keep-alive/WebSocket sockets so tests exit promptly.
      if (typeof server.closeAllConnections === 'function') server.closeAllConnections();
    }
  };
}

module.exports = { createApp };

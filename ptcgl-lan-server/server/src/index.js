'use strict';

const { loadConfig } = require('./config');
const { createApp } = require('./app');
const { createLogger } = require('./logger');

async function main() {
  const log = createLogger();
  const config = loadConfig();
  const app = await createApp({ config, log });
  log.info(`PTCGL LAN Server ${app.config.version} (Phase 1 foundation)`);
  log.info(`HTTP  : ${app.config.publicUrl}`);
  log.info(`WS    : ${app.config.wsPublicUrl}/ws`);
  log.info(`services.json: ${app.config.publicUrl}/services.json`);
  log.info(`partyId: ${app.config.partyId}`);
  if (!app.config.useTls) {
    log.warn('TLS is not configured. The game client community policy requires HTTPS/WSS outside loopback; see README for certificates.');
  }

  const shutdown = async () => {
    log.info('shutting down...');
    try { await app.close(); } catch { /* ignore */ }
    process.exit(0);
  };
  process.on('SIGINT', shutdown);
  process.on('SIGTERM', shutdown);
}

main().catch((err) => {
  console.error(err && err.stack ? err.stack : err);
  process.exit(1);
});

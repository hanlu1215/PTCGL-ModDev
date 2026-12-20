'use strict';

const fs = require('fs');
const path = require('path');
const { guessedPublicUrl } = require('./lan');

const DEFAULTS = {
  serverName: 'PTCGL LAN Server',
  partyId: 'lan',
  region: 'lan',
  serviceGroup: 'lan',
  bind: '0.0.0.0',
  port: 8080,
  publicUrl: '',            // e.g. https://192.168.1.10:8443 ; empty = auto-detect LAN IPv4
  tls: { certFile: '', keyFile: '' },
  discoveryEnabled: true,
  discoveryPort: 47820,
  dataDir: path.join(__dirname, '..', 'data'),
  contentDir: '',
  upstreamCdn: 'https://cdn.studio-prod.pokemon.com/',
  configCacheDir: '',
  captureEnabled: true,
  captureDir: '',
  defaultPlayerName: 'LAN Trainer',
  autoApproveLogin: false,
  gameVersion: '1.45.1.1340455',
  rainierDataDir: '',
  superAccounts: ['hanlu1215'],
  partyDir: '',
  partyPort: 5279,
  partyDataDir: '',
  internalPort: 0,
  managedDir: '',
  adminUsername: '',        // superuser for /accounts; empty = seed/default "admin" (PTCGL_LAN_ADMIN_USERNAME)
  adminPassword: '',        // optional plaintext override; hashed in memory (PTCGL_LAN_ADMIN_PASSWORD)
  version: '0.1.0'
};

function loadConfig({ configPath, env = process.env } = {}) {
  let fileConfig = {};
  const resolved = configPath || env.PTCGL_LAN_CONFIG || path.join(__dirname, '..', 'config.json');
  if (fs.existsSync(resolved)) {
    fileConfig = JSON.parse(fs.readFileSync(resolved, 'utf8'));
  }
  const cfg = Object.assign({}, DEFAULTS, fileConfig, {
    tls: Object.assign({}, DEFAULTS.tls, fileConfig.tls || {}),
    port: env.PTCGL_LAN_PORT ? parseInt(env.PTCGL_LAN_PORT, 10) : (fileConfig.port !== undefined ? fileConfig.port : DEFAULTS.port),
    bind: env.PTCGL_LAN_BIND || fileConfig.bind || DEFAULTS.bind,
    publicUrl: env.PTCGL_LAN_PUBLIC_URL || fileConfig.publicUrl || '',
    discoveryEnabled: env.PTCGL_LAN_DISCOVERY === '0' ? false : (fileConfig.discoveryEnabled !== undefined ? fileConfig.discoveryEnabled : DEFAULTS.discoveryEnabled),
    dataDir: env.PTCGL_LAN_DATA_DIR || fileConfig.dataDir || DEFAULTS.dataDir,
    contentDir: env.PTCGL_LAN_CONTENT_DIR || fileConfig.contentDir || '',
    upstreamCdn: env.PTCGL_LAN_UPSTREAM_CDN !== undefined ? env.PTCGL_LAN_UPSTREAM_CDN : (fileConfig.upstreamCdn !== undefined ? fileConfig.upstreamCdn : DEFAULTS.upstreamCdn),
    captureDir: env.PTCGL_LAN_CAPTURE_DIR || fileConfig.captureDir || '',
    configCacheDir: env.PTCGL_LAN_CONFIG_CACHE_DIR || fileConfig.configCacheDir || '',
    rainierDataDir: env.PTCGL_LAN_RAINIER_DATA_DIR || fileConfig.rainierDataDir || '',
    superAccounts: env.PTCGL_LAN_SUPER_ACCOUNTS
      ? env.PTCGL_LAN_SUPER_ACCOUNTS.split(',').map((s) => s.trim()).filter(Boolean)
      : (Array.isArray(fileConfig.superAccounts) ? fileConfig.superAccounts : DEFAULTS.superAccounts),
    partyDir: env.PTCGL_LAN_PARTY_DIR !== undefined ? env.PTCGL_LAN_PARTY_DIR : (fileConfig.partyDir || ''),
    partyPort: env.PTCGL_LAN_PARTY_PORT ? parseInt(env.PTCGL_LAN_PARTY_PORT, 10) : (fileConfig.partyPort || DEFAULTS.partyPort),
    partyDataDir: env.PTCGL_LAN_PARTY_DATA_DIR || fileConfig.partyDataDir || '',
    internalPort: env.PTCGL_LAN_INTERNAL_PORT ? parseInt(env.PTCGL_LAN_INTERNAL_PORT, 10) : (fileConfig.internalPort || 0),
    managedDir: env.RAINIER_ASSEMBLY_PATH || env.PTCGL_LAN_MANAGED_DIR || fileConfig.managedDir || '',
    adminUsername: env.PTCGL_LAN_ADMIN_USERNAME || fileConfig.adminUsername || DEFAULTS.adminUsername,
    adminPassword: env.PTCGL_LAN_ADMIN_PASSWORD || fileConfig.adminPassword || DEFAULTS.adminPassword
  });
  if (env.PTCGL_LAN_TLS_CERT) cfg.tls.certFile = env.PTCGL_LAN_TLS_CERT;
  if (env.PTCGL_LAN_TLS_KEY) cfg.tls.keyFile = env.PTCGL_LAN_TLS_KEY;
  if (env.PTCGL_LAN_CAPTURE === '0') cfg.captureEnabled = false;
  if (env.PTCGL_LAN_AUTO_APPROVE === '1') cfg.autoApproveLogin = true;
  cfg.configPath = resolved;
  return cfg;
}

function finalizeConfig(cfg, actualPort) {
  const useTls = !!(cfg.tls && cfg.tls.certFile && cfg.tls.keyFile);
  const port = actualPort || cfg.port;
  let pub = String(cfg.publicUrl || '').replace(/\/+$/, '');
  if (!pub) pub = guessedPublicUrl(port, useTls);
  cfg.publicUrl = pub;
  cfg.wsPublicUrl = pub.replace(/^http/, 'ws');
  cfg.useTls = useTls;
  cfg.wsPaths = ['/ws', '/socket', '/websocket'];
  return cfg;
}

module.exports = { loadConfig, finalizeConfig, DEFAULTS };

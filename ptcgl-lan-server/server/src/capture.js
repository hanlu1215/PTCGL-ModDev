'use strict';

const fs = require('fs');
const path = require('path');

function redactHeaders(headers) {
  const out = {};
  for (const [k, v] of Object.entries(headers || {})) {
    if (/authorization|cookie|token|passcode|secret/i.test(k)) out[k] = '<redacted>';
    else out[k] = v;
  }
  return out;
}

/**
 * Protocol capture helper for Phase 2: appends JSON lines for unhandled HTTP API
 * requests and STOMP frames under <dataDir>/capture/*.jsonl so the exact contract can
 * be studied from a redirected client.
 */
function createCapture(config, log) {
  const enabled = config.captureEnabled !== false;
  const dir = config.captureDir || path.join(config.dataDir, 'capture');
  let dirReady = false;
  const recent = [];

  function ensureDir() {
    if (dirReady) return;
    fs.mkdirSync(dir, { recursive: true });
    dirReady = true;
  }

  function append(file, entry) {
    if (!enabled) return;
    try {
      ensureDir();
      fs.appendFileSync(path.join(dir, file), JSON.stringify(entry) + '\n', 'utf8');
    } catch (err) {
      if (log) log.warn(`capture write failed (${file}): ${err.message}`);
      dirReady = false;
    }
  }

  function rememberEntry(entry) {
    recent.push(entry);
    if (recent.length > 200) recent.shift();
  }

  return {
    enabled,
    dir,
    recordHttp(method, urlPath, headers, bodyBuffer) {
      const body = Buffer.isBuffer(bodyBuffer) ? bodyBuffer : Buffer.alloc(0);
      const entry = {
        time: new Date().toISOString(),
        kind: 'http',
        method,
        path: urlPath,
        headers: redactHeaders(headers),
        bodyBytes: body.length,
        bodyPreviewBase64: body.length ? body.subarray(0, 1024).toString('base64') : ''
      };
      rememberEntry({ kind: 'http', method, path: urlPath, bodyBytes: body.length });
      append('http.jsonl', entry);
    },
    recordStomp(event) {
      const entry = Object.assign({ time: new Date().toISOString(), kind: 'stomp' }, event);
      rememberEntry({ kind: 'stomp', dir: entry.dir, command: entry.command, destination: entry.destination });
      append('stomp.jsonl', entry);
    },
    recent: () => recent.slice()
  };
}

module.exports = { createCapture, redactHeaders };

'use strict';

const fs = require('fs');
const fsp = fs.promises;
const nodePath = require('path');
const { sendText } = require('./http-util');

const MIME_BY_EXT = {
  '.gzip': 'application/gzip',
  '.json': 'application/json',
  '.txt': 'text/plain; charset=utf-8',
  '.bundle': 'application/octet-stream'
};

/**
 * LAN content / CDN handler for `/cdn/<relative-path>`.
 *
 * Lookup order:
 *  1. `<contentDir>/<relative-path>` (persistent mirror cache under dataDir)
 *  2. `<server>/seed/<relative-path>` (small files bundled with the server,
 *     currently the gzip localization tables)
 *  3. optional upstream fetch from config.upstreamCdn (default official CDN),
 *     cached into contentDir for later offline use.
 */
function createContentHandler(config, log) {
  const contentDir = config.contentDir || nodePath.join(config.dataDir, 'content');
  const seedDir = nodePath.join(__dirname, '..', 'seed');
  const upstreamBase = String(config.upstreamCdn === undefined ? 'https://cdn.studio-prod.pokemon.com/' : config.upstreamCdn || '').replace(/\/+$/, '');
  const inFlight = new Map();

  function safeRelative(rel) {
    let out;
    try { out = decodeURIComponent(rel); } catch { return null; }
    if (!out || out.startsWith('/') || out.includes('\\') || out.includes('\0')) return null;
    const parts = out.split('/');
    if (parts.some((p) => !p || p === '.' || p === '..')) return null;
    return out;
  }

  function mimeFor(rel) {
    return MIME_BY_EXT[nodePath.extname(rel).toLowerCase()] || 'application/octet-stream';
  }

  async function statFile(file) {
    try {
      const st = await fsp.stat(file);
      return st.isFile() ? st : null;
    } catch {
      return null;
    }
  }

  async function fetchUpstream(rel) {
    if (!upstreamBase) return null;
    if (inFlight.has(rel)) return inFlight.get(rel);
    const p = (async () => {
      const url = upstreamBase + '/' + rel.split('/').map(encodeURIComponent).join('/');
      try {
        const resp = await fetch(url, {
          headers: {
            'user-agent': 'client-sdk/63.0.0.0 (Windows; Desktop) client/1.45.1',
            'x-party-server-id': config.partyId || 'lan'
          },
          signal: AbortSignal.timeout(20000)
        });
        if (!resp.ok) {
          if (log) log.warn(`content upstream ${rel} -> HTTP ${resp.status}`);
          return null;
        }
        const buf = Buffer.from(await resp.arrayBuffer());
        const dest = nodePath.join(contentDir, ...rel.split('/'));
        await fsp.mkdir(nodePath.dirname(dest), { recursive: true });
        await fsp.writeFile(dest, buf);
        if (log) log.info(`content mirror fetched ${rel} (${buf.length} bytes)`);
        return buf;
      } catch (err) {
        if (log) log.warn(`content upstream ${rel} failed: ${err && err.message ? err.message : err}`);
        return null;
      } finally {
        inFlight.delete(rel);
      }
    })();
    inFlight.set(rel, p);
    return p;
  }

  async function handle(req, res, url) {
    if (!url.pathname.startsWith('/cdn/')) return false;
    // GameSettings is generated dynamically by services.js so its contentpath points at this
    // server's public URL (important for offline deployments where no upstream CDN is used).
    if (url.pathname.startsWith('/cdn/rainier/GameSettings/') && url.pathname.endsWith('/GameSettings.json')) {
      return false;
    }
    if (req.method !== 'GET' && req.method !== 'HEAD') {
      sendText(res, 405, 'Method not allowed');
      return true;
    }
    const rel = safeRelative(url.pathname.slice('/cdn/'.length));
    if (!rel) {
      sendText(res, 400, 'Bad content path');
      return true;
    }

    let buf = null;
    let source = null;
    for (const [dirName, dir] of [['cache', contentDir], ['seed', seedDir]]) {
      const file = nodePath.join(dir, ...rel.split('/'));
      const st = await statFile(file);
      if (st) {
        try {
          buf = await fsp.readFile(file);
          source = dirName;
          res.setHeader('Last-Modified', st.mtime.toUTCString());
          break;
        } catch { /* ignore */ }
      }
    }
    if (!buf) {
      buf = await fetchUpstream(rel);
      if (buf) source = 'upstream';
    }
    if (!buf) {
      if (log) log.info(`content 404 /cdn/${rel}`);
      sendText(res, 404, 'Not found in LAN content mirror: ' + rel);
      return true;
    }
    res.statusCode = 200;
    res.setHeader('Content-Type', mimeFor(rel));
    res.setHeader('Content-Length', String(buf.length));
    res.setHeader('Cache-Control', 'public, max-age=3600');
    if (req.method === 'HEAD') {
      res.end();
      return true;
    }
    res.end(buf);
    if (log && source !== 'seed') log.info(`content served /cdn/${rel} from ${source} (${buf.length} bytes)`);
    return true;
  }

  return { handle, contentDir, seedDir, upstreamBase };
}

module.exports = { createContentHandler };

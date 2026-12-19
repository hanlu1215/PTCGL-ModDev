'use strict';

const fs = require('fs');
const path = require('path');
const zlib = require('zlib');

/**
 * Minimal gunzip+tar extractor used to self-seed the official config-document cache
 * (~790 JSON files, 9.6MB compressed) on first start on a fresh NAS / Docker volume.
 */
function extractTarGz(tarGzPath, destDir) {
  const tar = zlib.gunzipSync(fs.readFileSync(tarGzPath));
  fs.mkdirSync(destDir, { recursive: true });
  let offset = 0;
  let count = 0;
  while (offset + 512 <= tar.length) {
    const header = tar.subarray(offset, offset + 512);
    if (header.every((b) => b === 0)) break;
    let name = header.subarray(0, 100).toString('utf8').replace(/\0.*$/, '');
    const prefix = header.subarray(345, 500).toString('utf8').replace(/\0.*$/, '');
    if (prefix) name = prefix + '/' + name;
    const sizeText = header.subarray(124, 136).toString('ascii').replace(/\0.*$/, '').trim();
    const size = parseInt(sizeText, 8) || 0;
    const type = String.fromCharCode(header[156] || 48);
    offset += 512;
    if (type === '0' || type === '\0') {
      let rel = name.replace(/^\.\//, '');
      if (rel.startsWith('config-cache/')) rel = rel.slice('config-cache/'.length);
      if (rel && !rel.includes('..') && !rel.startsWith('/')) {
        const out = path.join(destDir, ...rel.split('/'));
        fs.mkdirSync(path.dirname(out), { recursive: true });
        fs.writeFileSync(out, tar.subarray(offset, offset + size));
        count++;
      }
    }
    offset += Math.ceil(size / 512) * 512;
  }
  return count;
}

function dirFileCount(dir) {
  try {
    return fs.readdirSync(dir).filter((f) => f.endsWith('.json')).length;
  } catch {
    return 0;
  }
}

function ensureSeedData(config, log) {
  const cacheDir = config.configCacheDir || path.join(config.dataDir, 'config-cache');
  // If the configured cache already has the official documents, keep using it as-is.
  if (dirFileCount(cacheDir) >= 100) {
    config.configCacheDir = cacheDir;
    return;
  }
  const seedTar = path.join(__dirname, '..', 'seed', 'config-cache.tar.gz');
  if (!fs.existsSync(seedTar)) {
    config.configCacheDir = cacheDir;
    return;
  }
  try {
    const target = cacheDir || path.join(config.dataDir, 'config-cache');
    const count = extractTarGz(seedTar, target);
    config.configCacheDir = target;
    if (log) log.info(`seeded config cache: ${count} documents -> ${target}`);
  } catch (err) {
    if (log) log.warn(`config cache seed failed: ${err.message}`);
  }
}

module.exports = { ensureSeedData, extractTarGz };

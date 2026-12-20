#!/usr/bin/env node
'use strict';
/**
 * Verify a fully-offline content directory (data/content) built for the LAN server:
 *  - all official asset manifests + localization buckets exist
 *  - all official non-card bundle entries from the bundled catalog exist as non-empty files
 *  - the Chinese card-image manifest and every bundle hash match the manifest
 *
 * Usage:
 *   node scripts/verify-offline-content.mjs <content-dir> [--catalog offline-cdn-assets.json]
 */
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const args = process.argv.slice(2);
const contentDir = path.resolve(args.find((a) => !a.startsWith('--')) || path.join(__dirname, '..', '..', 'dist', 'ptcgl-offline-pack', 'data', 'content'));
const catalogArg = args.indexOf('--catalog');
const catalogPath = path.resolve(catalogArg >= 0 ? args[catalogArg + 1] : path.join(__dirname, 'offline-cdn-assets.json'));

function md5ShortBase64Url(data) {
  return crypto.createHash('md5').update(data).digest().subarray(0, 8)
    .toString('base64').replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}
function fail(msg) { console.error('FAIL: ' + msg); process.exitCode = 1; }

const versionDir = path.join('rainier', 'Content', 'StandaloneWindows64', '1.45.1');
const catalog = JSON.parse(fs.readFileSync(catalogPath, 'utf8'));
let ok = 0, bad = 0;

for (const [bucket, manifests] of Object.entries(catalog.manifests || {})) {
  for (const m of manifests) {
    const f = path.join(contentDir, versionDir, bucket, m);
    if (fs.existsSync(f) && fs.statSync(f).size > 0) ok++; else { bad++; fail('missing manifest ' + bucket + '/' + m); }
  }
}
for (const rel of catalog.localization || []) {
  const f = path.join(contentDir, versionDir, rel);
  if (fs.existsSync(f) && fs.statSync(f).size > 0) ok++; else { bad++; fail('missing localization ' + rel); }
}
for (const e of catalog.assets || []) {
  const f = path.join(contentDir, versionDir, e.bucket, e.name);
  if (fs.existsSync(f) && fs.statSync(f).size > 0) ok++; else { bad++; fail('missing asset ' + e.bucket + '/' + e.name); }
}
for (const e of catalog.fallbackCardBundles || []) {
  const f = path.join(contentDir, versionDir, e.bucket, e.name);
  if (fs.existsSync(f) && fs.statSync(f).size > 0) ok++; else { bad++; fail('missing fallback card bundle ' + e.bucket + '/' + e.name); }
}

const zhDir = path.join(contentDir, 'ptcgl-locale', 'windows');
const zhManifestPath = path.join(zhDir, 'manifest.json');
if (!fs.existsSync(zhManifestPath)) {
  bad++; fail('missing Chinese card manifest ' + zhManifestPath);
} else {
  ok++;
  const zh = JSON.parse(fs.readFileSync(zhManifestPath, 'utf8'));
  const hashes = (zh.bundles && zh.bundles.hash) || {};
  const entries = Object.entries(hashes);
  let zhBad = 0;
  for (const [name, expected] of entries) {
    const f = path.join(zhDir, 'bundles', name);
    if (!fs.existsSync(f) || fs.statSync(f).size === 0) { zhBad++; if (zhBad <= 5) fail('missing Chinese bundle ' + name); continue; }
    const actual = md5ShortBase64Url(fs.readFileSync(f));
    if (actual !== expected) { zhBad++; if (zhBad <= 5) fail('hash mismatch ' + name); }
  }
  if (zhBad) { bad += zhBad; fail(`Chinese card bundles: ${entries.length - zhBad}/${entries.length} valid`); }
  else { ok += entries.length; console.log(`Chinese card bundles: ${entries.length} verified`); }
}

console.log(`offline content verification: ok=${ok} bad=${bad} dir=${contentDir}`);
if (bad) process.exit(1);
console.log('OFFLINE CONTENT OK');

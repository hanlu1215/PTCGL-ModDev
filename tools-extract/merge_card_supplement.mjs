// Merges translations/zh-CN/cards_supplement.json (keyed by exact English text)
// into translations/zh-CN/cards.json (keyed by archetypeID -> column name).
//
// - cardName   : EN Card Name            -> written as "EN Card Name" (used for LocalizedCardName)
// - attackName : EN Attack Name[ 2..4]   -> written in place, with token + bracket-group check
// - attackText : EN Attack Text[ 2..4]   -> written in place, with token check
// Existing translations are kept unless empty; supplement fills missing fields.
//
// Usage: node tools-extract/merge_card_supplement.mjs [configCacheDir]
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { loadCardDbFile } from './decode_carddb.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..');
const DEFAULT_CACHE = path.join(process.env.USERPROFILE || process.env.HOME || '', 'AppData/LocalLow/pokemon/Pokemon TCG Live/config-cache');
const CACHE = process.argv[2] || DEFAULT_CACHE;
const CARDS_JSON = path.join(ROOT, 'translations/zh-CN/cards.json');
const SUPP_JSON = path.join(ROOT, 'translations/zh-CN/cards_supplement.json');
const MANIFEST_JSON = path.join(ROOT, 'translations/zh-CN/manifest.json');

// ---- token validation (mirrors src/PTCGL.Core/TextTokens.cs) ----
const bracePattern = /\{\{|\}\}|\{[^{}]*\}|[{}]/g;
const tagPattern = /<\/?([A-Za-z][^\s=>"]*)[^>]*>/g;
const bracketPattern = /\[[^\[\]]*\]/g;
const layoutTags = new Set(['b','i','u','s','br','color','size','align','nobr','indent','sup','sub','mark','alpha','cspace','line-height','line-indent','margin','voffset','lowercase','uppercase','smallcaps','allcaps','font-weight','pos','space','width','rotate','noparse','strikethrough','underline','span','p','strong','em']);
function extractTokens(text, includeBrackets) {
  const out = [];
  const matches = [];
  let m;
  bracePattern.lastIndex = 0;
  while ((m = bracePattern.exec(text))) matches.push({ i: m.index, v: m[0], name: null });
  tagPattern.lastIndex = 0;
  while ((m = tagPattern.exec(text))) matches.push({ i: m.index, v: m[0], name: m[1] });
  matches.sort((a, b) => a.i - b.i);
  for (const x of matches) {
    if (!x.name || !layoutTags.has(x.name.toLowerCase())) out.push(x.v);
  }
  if (includeBrackets) {
    bracketPattern.lastIndex = 0;
    while ((m = bracketPattern.exec(text))) out.push(m[0]);
  }
  return out;
}
function sameTokens(a, b, includeBrackets) {
  const l = extractTokens(a, includeBrackets);
  const r = extractTokens(b, includeBrackets);
  if (l.includes('{') || l.includes('}') || r.includes('{') || r.includes('}')) return false;
  l.sort(); r.sort();
  return l.length === r.length && l.every((v, i) => v === r[i]);
}
function passCheck(group, en, zh) {
  if (group === 'attackName') {
    if (!sameTokens(en, zh, false)) return false;
    const c = s => (s.match(bracketPattern) || []).length;
    return c(en) === c(zh);
  }
  if (group === 'attackText') return sameTokens(en, zh, false);
  return sameTokens(en, zh, true);
}
const stripSprites = s => String(s).replace(/<sprite[^>]*>/g, ' ').replace(/\s+/g, ' ').trim();

const supp = JSON.parse(fs.readFileSync(SUPP_JSON, 'utf8'));
const cards = JSON.parse(fs.readFileSync(CARDS_JSON, 'utf8'));
const files = fs.readdirSync(CACHE).filter(f => /^card-database-.*_en_0\.0\.json$/.test(f)).sort();

const FIELD_GROUPS = [
  ['cardName', ['EN Card Name']],
  ['attackName', ['EN Attack Name', 'EN Attack Name 2', 'EN Attack Name 3', 'EN Attack Name 4']],
  ['attackText', ['EN Attack Text', 'EN Attack Text 2', 'EN Attack Text 3', 'EN Attack Text 4']],
];

const stats = { fieldsApplied: 0, archetypesTouched: 0, skippedTokenMismatch: 0, skippedConflict: 0, supplementUsed: 0 };
const used = new Set();
const touched = new Set();

for (const f of files) {
  const db = loadCardDbFile(path.join(CACHE, f));
  for (const r of db.rows) {
    const arch = String(r.archetypeID);
    for (const [group, cols] of FIELD_GROUPS) {
      const map = supp[group] || {};
      for (const col of cols) {
        const en = r[col];
        if (!en) continue;
        if (!Object.prototype.hasOwnProperty.call(map, en)) continue;
        const zh = String(map[en] || '').trim();
        if (!zh) continue;
        used.add(group + ':' + en);
        const existing = cards[arch] && cards[arch][col];
        if (existing) {
          if (existing !== zh) stats.skippedConflict++;
          continue;
        }
        if (!passCheck(group, en, zh)) {
          stats.skippedTokenMismatch++;
          console.warn('token mismatch, skipped:', group, '|', en, '=>', zh);
          continue;
        }
        if (!cards[arch]) cards[arch] = {};
        cards[arch][col] = zh;
        const extra = cards[arch]['extraSearchText'] || r['extraSearchText'] || '';
        if (!extra.includes(zh)) cards[arch]['extraSearchText'] = (extra.trim() + ' ' + stripSprites(zh)).trim();
        stats.fieldsApplied++;
        touched.add(arch);
      }
    }
  }
}
stats.archetypesTouched = touched.size;
for (const group of Object.keys(supp)) {
  if (group === 'note') continue;
  for (const en of Object.keys(supp[group] || {})) {
    if (supp[group][en] && !used.has(group + ':' + en)) {
      console.warn('unused supplement entry (no matching missing card field):', group, '|', en);
    }
  }
}
stats.supplementUsed = used.size;

const sorted = {};
for (const k of Object.keys(cards).sort((a, b) => Number(a) - Number(b))) sorted[k] = cards[k];
fs.writeFileSync(CARDS_JSON, JSON.stringify(sorted, null, 1) + '\n', 'utf8');

const manifest = JSON.parse(fs.readFileSync(MANIFEST_JSON, 'utf8'));
manifest.generatedAt = new Date().toISOString();
manifest.cards = { ...(manifest.cards || {}), archetypesWithTranslation: Object.keys(sorted).length, lastSupplementMerge: stats };
if (!manifest.sources.some(s => s.project === 'translations/zh-CN/cards_supplement.json')) {
  manifest.sources.push({ project: 'manual-zh-CN-supplement', url: 'translations/zh-CN/cards_supplement.json', license: 'GPL-3.0', usage: 'Manual Simplified Chinese card name/attack/effect translations merged by tools-extract/merge_card_supplement.mjs' });
}
fs.writeFileSync(MANIFEST_JSON, JSON.stringify(manifest, null, 1) + '\n', 'utf8');
console.log(JSON.stringify(stats, null, 1));
console.log('cards.json bytes', fs.statSync(CARDS_JSON).size, 'archetypes', Object.keys(sorted).length);

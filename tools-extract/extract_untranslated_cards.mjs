// Extracts card fields that currently have no Chinese translation in
// translations/zh-CN/cards.json, deduplicated by English text, into a worklist
// for translators:  build/untranslated/cards_worklist.json
//
// Fields (matching PTCGL card table columns and CardFieldMap):
//   name        : EN Card Name -> LocalizedCardName
//   attackName  : EN Attack Name[ 2..4]
//   attackText  : EN Attack Text[ 2..4]
//
// Usage: node tools-extract/extract_untranslated_cards.mjs [configCacheDir] [outFile]
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { loadCardDbFile } from './decode_carddb.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..');
const DEFAULT_CACHE = path.join(process.env.USERPROFILE || process.env.HOME || '', 'AppData/LocalLow/pokemon/Pokemon TCG Live/config-cache');
const CACHE = process.argv[2] || DEFAULT_CACHE;
const OUT = process.argv[3] || path.join(ROOT, 'build/untranslated/cards_worklist.json');
const CARDS_JSON = path.join(ROOT, 'translations/zh-CN/cards.json');

const md5 = s => crypto.createHash('md5').update(s, 'utf8').digest('hex');
const cards = JSON.parse(fs.readFileSync(CARDS_JSON, 'utf8'));

const FIELD_GROUPS = [
  ['name', ['EN Card Name']],
  ['attackName', ['EN Attack Name', 'EN Attack Name 2', 'EN Attack Name 3', 'EN Attack Name 4']],
  ['attackText', ['EN Attack Text', 'EN Attack Text 2', 'EN Attack Text 3', 'EN Attack Text 4']],
];

const files = fs.readdirSync(CACHE).filter(f => /^card-database-.*_en_0\.0\.json$/.test(f)).sort();
const groups = { name: {}, attackName: {}, attackText: {} };
const stats = { files: files.length, rows: 0, rowsWithMissing: 0, occurrences: { name: 0, attackName: 0, attackText: 0 } };

for (const f of files) {
  const db = loadCardDbFile(path.join(CACHE, f));
  const setCode = db.tableName.replace(/_EN$/i, '');
  for (const r of db.rows) {
    stats.rows++;
    const archetypeId = String(r.archetypeID);
    const existing = cards[archetypeId] || {};
    let missing = false;
    for (const [group, cols] of FIELD_GROUPS) {
      for (const col of cols) {
        const en = r[col];
        if (!en) continue;
        if (existing[col]) continue;
        missing = true;
        stats.occurrences[group]++;
        const key = md5(en);
        if (!groups[group][key]) {
          groups[group][key] = {
            en,
            zh: '',
            count: 0,
            archetypeIds: [],
            cardIds: [],
            sets: [],
          };
        }
        const entry = groups[group][key];
        entry.count++;
        if (!entry.sets.includes(setCode)) entry.sets.push(setCode);
        if (entry.archetypeIds.length < 8 && !entry.archetypeIds.includes(r.archetypeID)) entry.archetypeIds.push(r.archetypeID);
        if (entry.cardIds.length < 8 && !entry.cardIds.includes(r.cardID)) entry.cardIds.push(r.cardID);
      }
    }
    if (missing) stats.rowsWithMissing++;
  }
}

const unique = { name: Object.keys(groups.name).length, attackName: Object.keys(groups.attackName).length, attackText: Object.keys(groups.attackText).length };
const output = {
  generatedAt: new Date().toISOString(),
  sourceCards: 'translations/zh-CN/cards.json',
  configCache: CACHE.replace(/\\/g, '/'),
  note: 'Fill "zh" for entries, keep {…} placeholders, <sprite> tags and [..] bracket groups consistent with en. Do not invent rules for unknown cards; leave zh empty to keep English.',
  stats: { ...stats, uniqueMissing: unique, totalUniqueMissing: unique.name + unique.attackName + unique.attackText },
  groups,
};
fs.mkdirSync(path.dirname(OUT), { recursive: true });
fs.writeFileSync(OUT, JSON.stringify(output, null, 1) + '\n', 'utf8');
console.log(JSON.stringify(output.stats, null, 1));
console.log('worklist written:', OUT, fs.statSync(OUT).size, 'bytes');

// Prototype generator: builds translations/zh-CN/{ui,cards}.json from the GPL-3.0 legacy
// translation data (Hill-98/ptcg-live-zh-mod) against the current game card databases.
// cards.json uses the field-oriented schema keyed by the game's stable archetypeID
// (same layout as Quaxly.Localization's cards content) so the runtime can rewrite
// DataTable columns directly with token validation.
// NOTE: development-time prototype; the maintained implementation lives under tools/.
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { loadCardDbFile } from './decode_carddb.mjs';

const ROOT = 'D:/PTCGL-ModDev';
const LEG = path.join(ROOT, 'reference/legacy-src/data');
const CACHE = 'C:/Users/hanlu/AppData/LocalLow/pokemon/Pokemon TCG Live/config-cache';
const OUT = path.join(ROOT, 'translations/zh-CN');

const md5 = s => crypto.createHash('md5').update(s, 'utf8').digest('hex');
const readJson = p => JSON.parse(fs.readFileSync(p, 'utf8'));
const stripSprites = s => String(s).replace(/<sprite[^>]*>/g, ' ').replace(/\s+/g, ' ').trim();

// ---- UI strings (stable internal loc IDs) ----
const uiAll = readJson(path.join(LEG, 'text_zh-CN/all.json'));
const uiStartup = readJson(path.join(LEG, 'text_zh-CN/startup.json'));
const ui = {};
for (const [k, v] of Object.entries({ ...uiAll, ...uiStartup })) {
  if (typeof v === 'string' && v !== '' && typeof k === 'string' && k !== '') ui[k.toLowerCase()] = v;
}

// ---- Cards (matched strictly by stable archetypeID / cardID from the game's card databases) ----
const zhNames = readJson(path.join(LEG, 'databases_zh-CN/names.json'));
const zhAttN = readJson(path.join(LEG, 'databases_zh-CN/attks-name.json'));
const zhAttT = readJson(path.join(LEG, 'databases_zh-CN/attks-text.json'));

const files = fs.readdirSync(CACHE).filter(f => /^card-database-.*_en_0\.0\.json$/.test(f)).sort();
const stats = { sets: 0, rows: 0, fieldHits: 0, archetypes: 0, conflicts: 0 };
// archetypeId -> field -> Map(candidateValue -> {count, firstIndex})
const byArchetype = new Map();
let rowIndex = 0;

for (const f of files) {
  const db = loadCardDbFile(path.join(CACHE, f));
  stats.sets++;
  for (const r of db.rows) {
    stats.rows++;
    rowIndex++;
    const archetypeId = r.archetypeID;
    if (!Number.isInteger(archetypeId)) continue;
    const fields = {};
    const enName = r['EN Card Name'] ?? '';
    const zhName = zhNames[md5(enName)];
    if (zhName) fields['EN Card Name'] = zhName;
    const searchBits = [];
    if (zhName) searchBits.push(stripSprites(zhName));
    for (let i = 0; i < 4; i++) {
      const suffix = i === 0 ? '' : ' ' + (i + 1);
      const an = r['EN Attack Name' + suffix] ?? '';
      const at = r['EN Attack Text' + suffix] ?? '';
      if (an) {
        const z = zhAttN[md5(an)];
        if (z) { fields['EN Attack Name' + suffix] = z; searchBits.push(stripSprites(z)); }
      }
      if (at) {
        const z = zhAttT[md5(at)];
        if (z) { fields['EN Attack Text' + suffix] = z; searchBits.push(stripSprites(z)); }
      }
    }
    const evo = r['evolvesInto'] ?? '';
    if (evo) {
      const z = zhNames[md5(evo)];
      if (z) fields['evolvesInto'] = z;
    }
    if (Object.keys(fields).length === 0) continue;
    const enExtra = r['extraSearchText'] ?? '';
    fields['extraSearchText'] = (enExtra + ' ' + searchBits.join(' ')).trim();
    stats.fieldHits += Object.keys(fields).length;

    let slot = byArchetype.get(archetypeId);
    if (!slot) { slot = new Map(); byArchetype.set(archetypeId, slot); }
    for (const [field, value] of Object.entries(fields)) {
      let cand = slot.get(field);
      if (!cand) { cand = new Map(); slot.set(field, cand); }
      const cur = cand.get(value);
      if (cur) cur.count++; else cand.set(value, { count: 1, first: rowIndex });
    }
  }
}

const cards = {};
for (const [archetypeId, slot] of byArchetype) {
  const fields = {};
  for (const [field, cand] of slot) {
    let best = null;
    for (const [value, info] of cand) {
      if (!best || info.count > best.info.count || (info.count === best.info.count && info.first > best.info.first)) {
        best = { value, info };
      }
    }
    if (cand.size > 1) stats.conflicts++;
    fields[field] = best.value;
  }
  cards[String(archetypeId)] = fields;
  stats.archetypes++;
}

fs.mkdirSync(OUT, { recursive: true });
const uiPath = path.join(OUT, 'ui.json');
const cardsPath = path.join(OUT, 'cards.json');
fs.writeFileSync(uiPath, JSON.stringify(ui, null, 1) + '\n', 'utf8');
fs.writeFileSync(cardsPath, JSON.stringify(cards, null, 1) + '\n', 'utf8');

const manifest = {
  schemaVersion: 2,
  locale: 'zh-CN',
  generatedAt: new Date().toISOString(),
  gameData: { cardDatabaseFiles: stats.sets, cardRows: stats.rows },
  ui: { keys: Object.keys(ui).length },
  cards: {
    format: 'flat archetypeID -> { "<source column>": "<zh translation>" }',
    archetypesWithTranslation: stats.archetypes,
    fieldTranslations: stats.fieldHits,
    fieldConflictsResolvedByMajority: stats.conflicts
  },
  sources: [
    {
      project: 'Hill-98/ptcg-live-zh-mod',
      url: 'https://github.com/Hill-98/ptcg-live-zh-mod',
      license: 'GPL-3.0',
      usage: 'Reused text_zh-CN (all.json, startup.json) and databases_zh-CN (names/attks-name/attks-text); card data remapped to stable archetypeID keys.'
    }
  ]
};
fs.writeFileSync(path.join(OUT, 'manifest.json'), JSON.stringify(manifest, null, 1) + '\n', 'utf8');
const glossary = readJson(path.join(LEG, 'dictionary.json'));
fs.writeFileSync(path.join(OUT, 'dictionary.json'), JSON.stringify(glossary, null, 1) + '\n', 'utf8');

console.log(JSON.stringify(manifest, null, 1));
console.log('ui bytes', fs.statSync(uiPath).size, 'cards bytes', fs.statSync(cardsPath).size);
const sampleKey = Object.keys(cards).find(k => cards[k]['EN Card Name'] === '喷火龙ex') || Object.keys(cards)[0];
console.log('sample', sampleKey, JSON.stringify(cards[sampleKey]).slice(0, 400));

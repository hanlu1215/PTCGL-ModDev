import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { loadCardDbFile } from './decode_carddb.mjs';

const CACHE = 'C:/Users/hanlu/AppData/LocalLow/pokemon/Pokemon TCG Live/config-cache';
const LEG = 'D:/PTCGL-ModDev/reference/legacy-src/data';
const md5 = s => crypto.createHash('md5').update(s, 'utf8').digest('hex');

const zhNames = JSON.parse(fs.readFileSync(path.join(LEG, 'databases_zh-CN/names.json'), 'utf8'));
const zhAttN = JSON.parse(fs.readFileSync(path.join(LEG, 'databases_zh-CN/attks-name.json'), 'utf8'));
const zhAttT = JSON.parse(fs.readFileSync(path.join(LEG, 'databases_zh-CN/attks-text.json'), 'utf8'));
const enNames = JSON.parse(fs.readFileSync(path.join(LEG, 'databases_untranslated/names.json'), 'utf8'));
const enAttN = JSON.parse(fs.readFileSync(path.join(LEG, 'databases_untranslated/attks-name.json'), 'utf8'));
const enAttT = JSON.parse(fs.readFileSync(path.join(LEG, 'databases_untranslated/attks-text.json'), 'utf8'));

const files = fs.readdirSync(CACHE).filter(f => /^card-database-.*_en_0\.0\.json$/.test(f));
let totalRows = 0, totalSets = 0, parseFail = [];
const colsSeen = new Set();
let nameHit = 0, nameMiss = 0, atkNameTotal = 0, atkNameHit = 0, atkTextTotal = 0, atkTextHit = 0;
let trainerRows = 0, energyRows = 0, pokemonRows = 0;
const missSamples = [];
const allIds = new Set();
let dupIds = 0;
for (const f of files) {
  try {
    const db = loadCardDbFile(path.join(CACHE, f));
    totalSets++;
    for (const c of db.cols) colsSeen.add(c.name);
    for (const r of db.rows) {
      totalRows++;
      const id = r.cardID;
      if (allIds.has(id)) dupIds++; else allIds.add(id);
      if (r.category === 0) pokemonRows++; else if (r.category === 1) trainerRows++; else energyRows++;
      const n = r['EN Card Name'] ?? '';
      if (zhNames[md5(n)]) nameHit++; else { nameMiss++; if (missSamples.length < 15) missSamples.push(id + ': ' + n); }
      for (let i = 0; i < 4; i++) {
        const suffix = i === 0 ? '' : ' ' + (i + 1);
        const an = r['EN Attack Name' + suffix] ?? '';
        const at = r['EN Attack Text' + suffix] ?? '';
        if (an) { atkNameTotal++; if (zhAttN[md5(an)]) atkNameHit++; }
        if (at) { atkTextTotal++; if (zhAttT[md5(at)]) atkTextHit++; }
      }
    }
  } catch (e) { parseFail.push(f + ': ' + e.message); }
}
console.log('sets parsed', totalSets, '/', files.length, 'fail', parseFail.length, parseFail.slice(0,3));
console.log('rows', totalRows, 'unique ids', allIds.size, 'dups', dupIds, 'pokemon', pokemonRows, 'trainer', trainerRows, 'energy', energyRows);
console.log('names hit', nameHit, 'miss', nameMiss, ((nameHit/totalRows)*100).toFixed(1)+'%');
console.log('attack names hit', atkNameHit, '/', atkNameTotal, ((atkNameHit/atkNameTotal)*100).toFixed(1)+'%');
console.log('attack texts hit', atkTextHit, '/', atkTextTotal, ((atkTextHit/atkTextTotal)*100).toFixed(1)+'%');
console.log('miss name samples:', missSamples);
console.log('legacy hash counts: names', Object.keys(zhNames).length, 'atkNames', Object.keys(zhAttN).length, 'atkTexts', Object.keys(zhAttT).length);
console.log('legacy en untranslated: names', Object.keys(enNames).length, 'atkNames', Object.keys(enAttN).length, 'atkTexts', Object.keys(enAttT).length);
console.log('columns seen:', [...colsSeen].sort().join(', '));

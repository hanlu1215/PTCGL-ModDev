import fs from 'node:fs';
const LEG = 'D:/PTCGL-ModDev/reference/legacy-src/data/';
const en = JSON.parse(fs.readFileSync(LEG + 'databases_untranslated/names.json', 'utf8'));
const zh = JSON.parse(fs.readFileSync(LEG + 'databases_zh-CN/names.json', 'utf8'));
const pairs = [];
for (const h in zh) if (en[h]) pairs.push([en[h], zh[h]]);
const pats = [/mega/i, /\bex$/i, /Energy/, /N's/, /Erika/, /Team Rocket/, /Hop's/, /Larry/, /Lillie/, /Acerola/, /Misty/, /Rosa/, /Zinnia/, /Wally/, /Lt\. Surge/, /Tate/, /Grimsley/, /Dawn/, /Fennel/, /Roxie/, /Gladion/, /Marnie/, /Cynthia/, /Iono/, /Boss/, /Professor/];
for (const p of pats) {
  const m = pairs.filter(([e]) => (typeof p === 'string' ? e.includes(p) : p.test(e)));
  if (m.length) {
    console.log('---', p, m.length);
    console.log(m.slice(0, 14).map(x => x[0] + ' => ' + x[1]).join('\n'));
  }
}

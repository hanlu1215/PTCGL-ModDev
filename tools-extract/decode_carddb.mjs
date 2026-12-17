// Decode PTCGL config-cache card database (CardDatabase.DataAccess.DataTableCustomFormatter format).
// Layout: marker-prefixed values (0 = value, 1 = DBNull, 2 = null) written through System.IO.BinaryWriter.
import fs from 'node:fs';

export function decodeDataTable(buf) {
  let pos = 0;
  const readMarker = () => buf[pos++];
  const read7BitInt = () => {
    let result = 0, shift = 0, b;
    do { b = buf[pos++]; result |= (b & 0x7f) << shift; shift += 7; } while (b & 0x80);
    return result;
  };
  const readDotNetString = () => {
    const len = read7BitInt();
    const s = buf.toString('utf8', pos, pos + len);
    pos += len;
    return s;
  };
  const readValue = (type) => {
    const marker = readMarker();
    if (marker === 1) return null; // DBNull
    if (marker !== 0) return undefined; // null
    switch (type) {
      case 'System.String': return readDotNetString();
      case 'System.Int32': { const v = buf.readInt32LE(pos); pos += 4; return v; }
      case 'System.UInt32': { const v = buf.readUInt32LE(pos); pos += 4; return v; }
      case 'System.Int64': { const v = buf.readBigInt64LE(pos); pos += 8; return Number(v); }
      case 'System.UInt64': { const v = buf.readBigUInt64LE(pos); pos += 8; return Number(v); }
      case 'System.Boolean': return buf[pos++] !== 0;
      case 'System.Byte':
      case 'CardDatabase.DataAccess.CardCategory': return buf[pos++];
      case 'System.Double': { const v = buf.readDoubleLE(pos); pos += 8; return v; }
      case 'System.Single': { const v = buf.readFloatLE(pos); pos += 4; return v; }
      default: throw new Error('unsupported type ' + type + ' at ' + pos);
    }
  };

  const readRawInt32 = () => { const v = buf.readInt32LE(pos); pos += 4; return v; };
  // Table name and row values are written through marker-prefixed delegates; column
  // names/types and the two counts are written raw via BinaryWriter.
  const tableName = readValue('System.String');
  const colCount = readRawInt32();
  const cols = [];
  for (let i = 0; i < colCount; i++) {
    const name = readDotNetString();
    const type = readDotNetString();
    cols.push({ name, type });
  }
  const rowCount = readRawInt32();
  const rows = [];
  for (let r = 0; r < rowCount; r++) {
    const row = {};
    for (const c of cols) row[c.name] = readValue(c.type);
    rows.push(row);
  }
  return { tableName, cols, rows, consumed: pos, total: buf.length };
}

export function loadCardDbFile(file) {
  const j = JSON.parse(fs.readFileSync(file, 'utf8'));
  const raw = Buffer.from(j.keys.table.contentBinary, 'base64');
  const dt = decodeDataTable(raw);
  return { id: j.id, revision: j.revision, ...dt };
}

if (process.argv[1] && process.argv[1].endsWith('decode_carddb.mjs')) {
  const file = process.argv[2];
  const db = loadCardDbFile(file);
  console.log('id', db.id, 'revision', db.revision);
  console.log('table', db.tableName, 'cols', db.cols.length, 'rows', db.rows.length, 'consumed', db.consumed, '/', db.total);
  console.log('columns:', db.cols.map(c => c.name + ':' + c.type.split('.').pop()).join(', '));
  const sample = db.rows[0];
  const out = {};
  for (const k of ['cardID', 'EN Card Name', 'LocalizedCardName', 'EN Type', 'EN Attack Name', 'EN Attack Text', 'EN Attack Name 2', 'EN Attack Text 2', 'EN Evolves From', 'extraSearchText', 'category', 'HP', 'Retreat', 'EN Weakness Type', 'Weakness Amount', 'EN Resistance Type', 'Resistance Amount', 'archetypeID', 'longFormID', 'setCode', 'seriesCode']) {
    if (k in sample) out[k] = sample[k];
  }
  console.log('sample:', JSON.stringify(out, null, 1));
}

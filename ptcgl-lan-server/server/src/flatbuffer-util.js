'use strict';

/**
 * Minimal FlatBuffers table reader for logging / extracting string and scalar fields from
 * client requests (RegisterRequest, AuthRequest, ...). Only supports root tables with
 * inline strings/scalars — enough for Phase 2 protocol capture and account identity.
 */
function readTableStrings(buf) {
  const out = [];
  if (!Buffer.isBuffer(buf) || buf.length < 8) return out;
  try {
    const tablePos = buf.readUInt32LE(0);
    if (tablePos + 4 > buf.length) return out;
    const vtableRel = buf.readInt32LE(tablePos);
    const vtablePos = tablePos - vtableRel;
    if (vtablePos < 0 || vtablePos + 4 > buf.length) return out;
    const vtableSize = buf.readUInt16LE(vtablePos);
    const fieldCount = Math.max(0, Math.floor((vtableSize - 4) / 2));
    for (let i = 0; i < fieldCount; i++) {
      const fieldOff = buf.readUInt16LE(vtablePos + 4 + i * 2);
      if (!fieldOff) { out.push(null); continue; }
      const fieldPos = tablePos + fieldOff;
      if (fieldPos + 4 > buf.length) { out.push(null); continue; }
      const strPos = fieldPos + buf.readUInt32LE(fieldPos);
      if (strPos + 4 > buf.length) { out.push(null); continue; }
      const len = buf.readUInt32LE(strPos);
      if (strPos + 4 + len > buf.length) { out.push(null); continue; }
      out.push(buf.subarray(strPos + 4, strPos + 4 + len).toString('utf8'));
    }
  } catch {
    return out;
  }
  return out;
}

function readFieldStrings(buf, maxFields) {
  const all = readTableStrings(buf);
  return maxFields ? all.slice(0, maxFields) : all;
}

function decodeConfigGetMultipleIds(buf) {
  const ids = [];
  if (!Buffer.isBuffer(buf) || buf.length < 8) return ids;
  try {
    const root = buf.readUInt32LE(0);
    const vt = root - buf.readInt32LE(root);
    const vtableSize = buf.readUInt16LE(vt);
    if (vtableSize < 6) return ids;
    const f0 = buf.readUInt16LE(vt + 4);
    if (!f0) return ids;
    const fpos = root + f0;
    const vec = fpos + buf.readUInt32LE(fpos);
    const n = buf.readUInt32LE(vec);
    for (let i = 0; i < n; i++) {
      const elemPos = vec + 4 + i * 4;
      const tblPos = elemPos + buf.readUInt32LE(elemPos);
      const vt2 = tblPos - buf.readInt32LE(tblPos);
      const off = buf.readUInt16LE(vt2 + 4);
      if (!off) { ids.push(''); continue; }
      const fp = tblPos + off;
      const sp = fp + buf.readUInt32LE(fp);
      const len = buf.readUInt32LE(sp);
      ids.push(buf.subarray(sp + 4, sp + 4 + len).toString('utf8'));
    }
  } catch { /* ignore */ }
  return ids;
}

function fieldTarget(buf, fieldIndex) {
  if (!Buffer.isBuffer(buf) || buf.length < 8) return null;
  try {
    const tablePos = buf.readUInt32LE(0);
    if (tablePos + 4 > buf.length) return null;
    const vtablePos = tablePos - buf.readInt32LE(tablePos);
    if (vtablePos < 0 || vtablePos + 4 > buf.length) return null;
    const vtableSize = buf.readUInt16LE(vtablePos);
    if (vtablePos + 4 + fieldIndex * 2 + 2 > vtablePos + vtableSize) return null;
    const fieldOff = buf.readUInt16LE(vtablePos + 4 + fieldIndex * 2);
    if (!fieldOff) return null;
    const fieldPos = tablePos + fieldOff;
    if (fieldPos + 4 > buf.length) return null;
    return fieldPos + buf.readUInt32LE(fieldPos);
  } catch {
    return null;
  }
}

function readTableStringField(buf, fieldIndex) {
  const strPos = fieldTarget(buf, fieldIndex);
  if (strPos == null || strPos + 4 > buf.length) return '';
  try {
    const len = buf.readUInt32LE(strPos);
    if (strPos + 4 + len > buf.length) return '';
    return buf.subarray(strPos + 4, strPos + 4 + len).toString('utf8');
  } catch {
    return '';
  }
}

function readTableStringVector(buf, fieldIndex) {
  const out = [];
  const vec = fieldTarget(buf, fieldIndex);
  if (vec == null || vec + 4 > buf.length) return out;
  try {
    const n = buf.readUInt32LE(vec);
    if (n > 10000) return out;
    for (let i = 0; i < n; i++) {
      const elemPos = vec + 4 + i * 4;
      if (elemPos + 4 > buf.length) break;
      const strPos = elemPos + buf.readUInt32LE(elemPos);
      if (strPos + 4 > buf.length) break;
      const len = buf.readUInt32LE(strPos);
      if (strPos + 4 + len > buf.length) break;
      out.push(buf.subarray(strPos + 4, strPos + 4 + len).toString('utf8'));
    }
  } catch { /* ignore */ }
  return out;
}

function scalarFieldPos(buf, tablePos, fieldIndex) {
  const vtablePos = tablePos - buf.readInt32LE(tablePos);
  if (vtablePos < 0 || vtablePos + 4 > buf.length) return -1;
  const fieldOff = buf.readUInt16LE(vtablePos + 4 + fieldIndex * 2);
  if (!fieldOff) return -1;
  return tablePos + fieldOff;
}

function readScalarAt(buf, pos, kind) {
  if (pos < 0 || pos + (kind === 'int32' ? 4 : 8) > buf.length) return kind === 'int32' ? 0 : 0n;
  if (kind === 'int32') return buf.readInt32LE(pos);
  return buf.readBigInt64LE(pos);
}

function decodePlayerItems(buf, fieldIndex) {
  const items = [];
  const vec = fieldTarget(buf, fieldIndex);
  if (vec == null || vec + 4 > buf.length) return items;
  try {
    const n = buf.readUInt32LE(vec);
    if (n > 100000) return items;
    for (let i = 0; i < n; i++) {
      const elemPos = vec + 4 + i * 4;
      if (elemPos + 4 > buf.length) break;
      const tablePos = elemPos + buf.readUInt32LE(elemPos);
      const hi = readScalarAt(buf, scalarFieldPos(buf, tablePos, 0), 'int64');
      const lo = readScalarAt(buf, scalarFieldPos(buf, tablePos, 1), 'int64');
      const count = readScalarAt(buf, scalarFieldPos(buf, tablePos, 2), 'int32');
      items.push({ hi, lo, count });
    }
  } catch { /* ignore */ }
  return items;
}

function decodeCreateCollectionRequest(buf) {
  return {
    name: readTableStringField(buf, 0),
    items: decodePlayerItems(buf, 1),
    metadata: readTableStringField(buf, 2)
  };
}

function decodeUpdateCollectionRequest(buf) {
  return {
    collectionId: readTableStringField(buf, 0),
    name: readTableStringField(buf, 1),
    items: decodePlayerItems(buf, 2),
    metadata: readTableStringField(buf, 3)
  };
}

function tableTargetPos(buf, tablePos, fieldIndex) {
  if (!Buffer.isBuffer(buf) || tablePos < 0 || tablePos + 4 > buf.length) return null;
  try {
    const vtablePos = tablePos - buf.readInt32LE(tablePos);
    if (vtablePos < 0 || vtablePos + 4 > buf.length) return null;
    const vtableSize = buf.readUInt16LE(vtablePos);
    if (vtablePos + 4 + fieldIndex * 2 + 2 > vtablePos + vtableSize) return null;
    const fieldOff = buf.readUInt16LE(vtablePos + 4 + fieldIndex * 2);
    if (!fieldOff) return null;
    const fieldPos = tablePos + fieldOff;
    if (fieldPos + 4 > buf.length) return null;
    return fieldPos + buf.readUInt32LE(fieldPos);
  } catch {
    return null;
  }
}

function tableString(buf, tablePos, fieldIndex) {
  const strPos = tableTargetPos(buf, tablePos, fieldIndex);
  if (strPos == null || strPos + 4 > buf.length) return '';
  try {
    const len = buf.readUInt32LE(strPos);
    if (strPos + 4 + len > buf.length) return '';
    return buf.subarray(strPos + 4, strPos + 4 + len).toString('utf8');
  } catch {
    return '';
  }
}

function tableBytes(buf, tablePos, fieldIndex) {
  const vec = tableTargetPos(buf, tablePos, fieldIndex);
  if (vec == null || vec + 4 > buf.length) return Buffer.alloc(0);
  try {
    const len = buf.readUInt32LE(vec);
    if (vec + 4 + len > buf.length) return Buffer.alloc(0);
    return Buffer.from(buf.subarray(vec + 4, vec + 4 + len));
  } catch {
    return Buffer.alloc(0);
  }
}

function tableInt64(buf, tablePos, fieldIndex) {
  if (!Buffer.isBuffer(buf) || tablePos < 0 || tablePos + 4 > buf.length) return 0n;
  try {
    const vtablePos = tablePos - buf.readInt32LE(tablePos);
    if (vtablePos < 0 || vtablePos + 4 > buf.length) return 0n;
    const vtableSize = buf.readUInt16LE(vtablePos);
    if (vtablePos + 4 + fieldIndex * 2 + 2 > vtablePos + vtableSize) return 0n;
    const fieldOff = buf.readUInt16LE(vtablePos + 4 + fieldIndex * 2);
    if (!fieldOff) return 0n;
    const pos = tablePos + fieldOff;
    if (pos + 8 > buf.length) return 0n;
    return buf.readBigInt64LE(pos);
  } catch {
    return 0n;
  }
}

function rootTablePos(buf) {
  if (!Buffer.isBuffer(buf) || buf.length < 8) return -1;
  try {
    const pos = buf.readUInt32LE(0);
    return pos + 4 <= buf.length ? pos : -1;
  } catch {
    return -1;
  }
}

function jsonStringifyExact(value) {
  const marker = '__PTCGL_BIGINT_';
  return JSON.stringify(value, (k, v) => {
    if (typeof v === 'bigint') return marker + v.toString() + '__';
    return v;
  }).replace(new RegExp('"' + marker + '(-?\\d+)__"', 'g'), '$1');
}

module.exports = {
  readTableStrings,
  readFieldStrings,
  readTableStringField,
  readTableStringVector,
  tableTargetPos,
  tableString,
  tableBytes,
  tableInt64,
  rootTablePos,
  decodeConfigGetMultipleIds,
  decodePlayerItems,
  decodeCreateCollectionRequest,
  decodeUpdateCollectionRequest,
  jsonStringifyExact
};

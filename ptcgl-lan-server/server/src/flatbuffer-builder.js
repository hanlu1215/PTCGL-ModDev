'use strict';

/**
 * Minimal backward-writing FlatBuffers builder for the small set of binary responses
 * the LAN server needs to send over STOMP (friends list, status notifications, ...).
 */
class FlatBufferBuilder {
  constructor(initialSize = 1024) {
    this.buf = Buffer.alloc(initialSize);
    this.space = initialSize;
    this.minalign = 1;
    this.vtable = null;
    this.objectEnd = 0;
    this.vectorNumElems = 0;
  }

  offset() {
    return this.buf.length - this.space;
  }

  grow(needed) {
    if (this.space >= needed) return;
    let newSize = this.buf.length * 2;
    while (newSize - this.offset() < needed) newSize *= 2;
    const next = Buffer.alloc(newSize);
    this.buf.copy(next, newSize - this.buf.length);
    this.space += newSize - this.buf.length;
    this.buf = next;
  }

  pad(n) {
    for (let i = 0; i < n; i++) this.placeByte(0);
  }

  prep(size, additionalBytes) {
    if (size > this.minalign) this.minalign = size;
    const alignSize = ((~(this.buf.length - this.space + additionalBytes)) + 1) & (size - 1);
    this.grow(alignSize + size + additionalBytes);
    this.pad(alignSize);
  }

  placeByte(v) {
    this.grow(1);
    this.space -= 1;
    this.buf.writeInt8(v << 24 >> 24, this.space);
  }

  placeUint16(v) {
    this.grow(2);
    this.space -= 2;
    this.buf.writeUInt16LE(v & 0xffff, this.space);
  }

  placeUint32(v) {
    this.grow(4);
    this.space -= 4;
    this.buf.writeUInt32LE(v >>> 0, this.space);
  }

  placeInt32(v) {
    this.grow(4);
    this.space -= 4;
    this.buf.writeInt32LE(v | 0, this.space);
  }

  placeInt64(v) {
    this.grow(8);
    this.space -= 8;
    this.buf.writeBigInt64LE(BigInt(v), this.space);
  }

  addByte(v) { this.prep(1, 0); this.placeByte(v); }
  addUint16(v) { this.prep(2, 0); this.placeUint16(v); }
  addUint32(v) { this.prep(4, 0); this.placeUint32(v); }
  addInt32(v) { this.prep(4, 0); this.placeInt32(v); }
  addInt64(v) { this.prep(8, 0); this.placeInt64(v); }

  placeOffset(off) {
    this.placeUint32(this.offset() + 4 - off);
  }

  addOffset(off) {
    this.prep(4, 0);
    this.placeOffset(off);
  }

  createString(value) {
    const bytes = Buffer.from(value == null ? '' : String(value), 'utf8');
    this.prep(4, bytes.length + 1);
    this.placeByte(0);
    for (let i = bytes.length - 1; i >= 0; i--) this.placeByte(bytes[i]);
    this.placeUint32(bytes.length);
    return this.offset();
  }

  createByteVector(bytes) {
    const data = Buffer.from(bytes || []);
    // align elements (ubyte)
    this.startVector(1, data.length, 1);
    for (let i = data.length - 1; i >= 0; i--) this.placeByte(data[i]);
    return this.endVector();
  }

  startVector(elemSize, numElems, alignment) {
    this.vectorNumElems = numElems;
    this.prep(4, elemSize * numElems);
    this.prep(alignment, elemSize * numElems);
  }

  endVector() {
    this.placeUint32(this.vectorNumElems);
    return this.offset();
  }

  startObject(numFields) {
    this.vtable = new Array(numFields).fill(0);
    this.objectEnd = this.offset();
  }

  slot(index) {
    if (this.vtable[index] === 0) this.vtable[index] = this.offset();
  }

  addFieldOffset(index, off) {
    if (off !== 0 && off !== undefined && off !== null) { this.addOffset(off); this.slot(index); }
  }

  addFieldBool(index, value) {
    if (value) { this.addByte(1); this.slot(index); }
  }

  addFieldInt64(index, value) {
    if (value !== 0 && value !== 0n && value !== undefined && value !== null) { this.addInt64(value); this.slot(index); }
  }

  addFieldInt32(index, value) {
    if (value !== 0 && value !== undefined && value !== null) { this.addInt32(value); this.slot(index); }
  }

  endObject() {
    const vtable = this.vtable;
    this.addInt32(0);
    const objectOffset = this.offset();
    const objectSize = objectOffset - this.objectEnd;
    for (let i = 0; i < vtable.length; i++) {
      vtable[i] = vtable[i] === 0 ? 0 : objectOffset - vtable[i];
    }
    let last = vtable.length - 1;
    while (last >= 0 && vtable[last] === 0) last--;
    const vtableSize = (last + 3) * 2;
    this.prep(2, vtableSize);
    for (let i = last; i >= 0; i--) this.addUint16(vtable[i]);
    this.addUint16(objectSize);
    this.addUint16(vtableSize);
    const vtableOffset = this.offset();
    // Patch the soffset at the table start (tableAddr - vtableAddr, positive).
    const tableIndex = this.buf.length - objectOffset;
    this.buf.writeInt32LE(vtableOffset - objectOffset, tableIndex);
    this.vtable = null;
    return objectOffset;
  }

  finish(rootOffset) {
    this.prep(this.minalign, 4);
    this.addOffset(rootOffset);
    return this.buf.subarray(this.space);
  }
}

function buildSignedAccountId(b, accountIdStringOffset, issuedAt) {
  const sigVec = b.createByteVector([]);
  b.startObject(3);
  b.addFieldOffset(0, accountIdStringOffset);
  b.addFieldInt64(1, BigInt(issuedAt || Date.now()));
  b.addFieldOffset(2, sigVec);
  return b.endObject();
}

/**
 * Encode GetAllFriendsResponse { friend_infos: [FriendInfo] } for the STOMP
 * `GetAllFriendsResponse` message.
 */
function encodeGetAllFriendsResponse(friends) {
  const b = new FlatBufferBuilder(1024);
  const friendOffsets = [];
  for (const f of (friends || [])) {
    const friendshipIdOff = b.createString(f.friendshipId || '');
    const accountIdOff = b.createString(f.friendAccountId || '');
    const screenNameOff = b.createString(f.friendScreenName || '');
    // empty friend_profile_data vector
    b.startVector(4, 0, 4);
    const profileVec = b.endVector();
    const signedOff = buildSignedAccountId(b, accountIdOff, Date.now());
    b.startObject(6);
    b.addFieldOffset(0, friendshipIdOff);
    b.addFieldOffset(1, accountIdOff);
    b.addFieldOffset(2, screenNameOff);
    b.addFieldOffset(3, profileVec);
    b.addFieldBool(4, !!f.online);
    b.addFieldOffset(5, signedOff);
    friendOffsets.push(b.endObject());
  }
  b.startVector(4, friendOffsets.length, 4);
  for (let i = friendOffsets.length - 1; i >= 0; i--) b.placeOffset(friendOffsets[i]);
  const vecOff = b.endVector();
  b.startObject(1);
  b.addFieldOffset(0, vecOff);
  const root = b.endObject();
  return b.finish(root);
}

function encodeFriendOnlineStatusNotification({ accountId, ptcsAccountId, screenName, online }) {
  // Fields: 0 ptcs_account_id, 1 screen_name, 2 online, 3 account_id
  const b = new FlatBufferBuilder(256);
  const accountIdOff = b.createString(accountId || ptcsAccountId || '');
  const ptcsOff = b.createString(ptcsAccountId || accountId || '');
  const nameOff = b.createString(screenName || '');
  b.startObject(4);
  b.addFieldOffset(0, ptcsOff);
  b.addFieldOffset(1, nameOff);
  b.addFieldBool(2, !!online);
  b.addFieldOffset(3, accountIdOff);
  const root = b.endObject();
  return b.finish(root);
}

function encodeSignedMatchContext({ mmToken, issuedAt, matchContext, signature }) {
  // Fields: 0 mm_token, 1 issued_at, 2 match_context bytes, 3 signature bytes
  const b = new FlatBufferBuilder(512);
  const tokenOff = b.createString(mmToken || '');
  const ctxVec = b.createByteVector(matchContext || Buffer.alloc(0));
  const sigVec = b.createByteVector(signature || Buffer.alloc(0));
  b.startObject(4);
  b.addFieldOffset(0, tokenOff);
  b.addFieldInt64(1, BigInt(issuedAt || Date.now()));
  b.addFieldOffset(2, ctxVec);
  b.addFieldOffset(3, sigVec);
  const root = b.endObject();
  return b.finish(root);
}

function encodeDirectMatchInvitation({ sourceAccountId, mmToken, issuedAt, sharedContext, signature, clientVersion, timeOffsetSeconds }) {
  // Fields: 0 source_account_id, 1 mm_token, 2 issued_at, 3 shared_context,
  // 4 signature, 5 client_version, 6 time_offset_seconds
  const b = new FlatBufferBuilder(512);
  const srcOff = b.createString(sourceAccountId || '');
  const tokenOff = b.createString(mmToken || '');
  const ctxVec = b.createByteVector(sharedContext || Buffer.alloc(0));
  const sigVec = b.createByteVector(signature || Buffer.alloc(0));
  const verOff = b.createString(clientVersion || '');
  b.startObject(7);
  b.addFieldOffset(0, srcOff);
  b.addFieldOffset(1, tokenOff);
  b.addFieldInt64(2, BigInt(issuedAt || Date.now()));
  b.addFieldOffset(3, ctxVec);
  b.addFieldOffset(4, sigVec);
  b.addFieldOffset(5, verOff);
  b.addFieldInt64(6, BigInt(timeOffsetSeconds || 0));
  const root = b.endObject();
  return b.finish(root);
}

function encodeCancellationToken({ mmToken, issuedAt, signature }) {
  // Fields: 0 mm_token, 1 issued_at, 2 signature
  const b = new FlatBufferBuilder(256);
  const tokenOff = b.createString(mmToken || '');
  const sigVec = b.createByteVector(signature || Buffer.alloc(0));
  b.startObject(3);
  b.addFieldOffset(0, tokenOff);
  b.addFieldInt64(1, BigInt(issuedAt || Date.now()));
  b.addFieldOffset(2, sigVec);
  const root = b.endObject();
  return b.finish(root);
}

function encodeMatchmakingDenied({ txid, message, errorCode }) {
  // Fields: 0 txid, 1 message, 2 error_code
  const b = new FlatBufferBuilder(256);
  const msgOff = b.createString(message || '');
  b.startObject(3);
  b.addFieldInt64(0, BigInt(txid || 0));
  b.addFieldOffset(1, msgOff);
  b.addFieldInt32(2, errorCode || 0);
  const root = b.endObject();
  return b.finish(root);
}

function encodeMatchmakingCancelled(txid) {
  // Fields: 0 txid
  const b = new FlatBufferBuilder(128);
  b.startObject(1);
  b.addFieldInt64(0, BigInt(txid || 0));
  const root = b.endObject();
  return b.finish(root);
}

module.exports = {
  FlatBufferBuilder,
  encodeGetAllFriendsResponse,
  encodeFriendOnlineStatusNotification,
  encodeSignedMatchContext,
  encodeDirectMatchInvitation,
  encodeCancellationToken,
  encodeMatchmakingDenied,
  encodeMatchmakingCancelled
};

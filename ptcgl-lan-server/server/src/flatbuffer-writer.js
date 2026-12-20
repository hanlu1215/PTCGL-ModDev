'use strict';

/**
 * Hand-written FlatBuffers encoders for the small set of server response tables the
 * LAN server currently needs (application/octet-stream codec).
 * Layout matches the generated C# types in ClientNetworking (FlatBuffers 24.3.25):
 *   table TokenResponse { access_token:string; account_data:string; }
 *   table ErrorResponse? (not yet needed)
 */
function encodeTokenResponse(accessToken, accountData) {
  const tokenBuf = Buffer.from(String(accessToken == null ? '' : accessToken), 'utf8');
  const dataBuf = Buffer.from(String(accountData == null ? '' : accountData), 'utf8');

  // Layout:
  //  0..4   root table offset (= 4)
  //  4..16  table: soffset(-12), uoffset(field0), uoffset(field1)
  // 16..24  vtable: size 8, table size 12, field0 off 4, field1 off 8
  // 24..    access_token string, account_data string
  const tablePos = 4;
  const vtablePos = 16;
  const str1Pos = 24;
  const str2Pos = str1Pos + 4 + tokenBuf.length + 1;
  const total = str2Pos + 4 + dataBuf.length + 1;
  const buf = Buffer.alloc(total);

  buf.writeUInt32LE(tablePos, 0);
  buf.writeInt32LE(tablePos - vtablePos, tablePos); // soffset = 4 - 16 = -12
  buf.writeUInt32LE(str1Pos - (tablePos + 4), tablePos + 4);
  buf.writeUInt32LE(str2Pos - (tablePos + 8), tablePos + 8);

  buf.writeUInt16LE(8, vtablePos);
  buf.writeUInt16LE(12, vtablePos + 2);
  buf.writeUInt16LE(4, vtablePos + 4);
  buf.writeUInt16LE(8, vtablePos + 6);

  buf.writeUInt32LE(tokenBuf.length, str1Pos);
  tokenBuf.copy(buf, str1Pos + 4);
  buf[str1Pos + 4 + tokenBuf.length] = 0;

  buf.writeUInt32LE(dataBuf.length, str2Pos);
  dataBuf.copy(buf, str2Pos + 4);
  buf[str2Pos + 4 + dataBuf.length] = 0;
  return buf;
}

/**
 * table HeartbeatPayload { time_sent: long; }
 * Client uses time_sent as server epoch milliseconds (WebsocketWrapper.CurrentServerTime).
 */
function encodeHeartbeatPayload(timeSentMs) {
  // 0..4 root offset (= 8)
  // 8..24 table: soffset(-16), int64 time_sent at table+8 (file offset 16)
  // 24..30 vtable: size 6, table size 16, field0 offset 8
  const buf = Buffer.alloc(30);
  buf.writeUInt32LE(8, 0);
  buf.writeInt32LE(8 - 24, 8);
  buf.writeBigInt64LE(BigInt(Math.trunc(timeSentMs)), 16);
  buf.writeUInt16LE(6, 24);
  buf.writeUInt16LE(16, 26);
  buf.writeUInt16LE(8, 28);
  return buf;
}

module.exports = { encodeTokenResponse, encodeHeartbeatPayload };

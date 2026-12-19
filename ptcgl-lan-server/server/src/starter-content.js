'use strict';

const fs = require('fs');
const path = require('path');

// Starter decks and starter outfits follow Quaxly.PartyBar (Apache-2.0):
// - apps/account/src/db/starterDecks.json
// - packages/shared/src/game/avatar.ts (STARTER_OUTFITS / starterCustomizations)
// - apps/api/src/outfits.ts (Guid.ToByteArray little-endian hi/lo conversion)

const ITEM_GUID_RE = /^([0-9a-f]{8})-([0-9a-f]{4})-([0-9a-f]{4})-([0-9a-f]{4})-([0-9a-f]{12})$/i;

function countedGuid(guid, count) {
  const m = ITEM_GUID_RE.exec(String(guid || '').trim());
  if (!m) throw new Error(`Invalid item GUID: ${guid}`);
  const [, a, b, c, d, e] = m;
  const hi = BigInt.asIntN(64, BigInt(`0x${c}${b}${a}`));
  const lo = Buffer.from(d + e, 'hex').readBigInt64LE(0);
  return { hi, lo, count: Number(count) || 1 };
}

function loadStarterDecks() {
  const file = path.join(__dirname, '..', 'seed', 'starter-decks.json');
  const raw = JSON.parse(fs.readFileSync(file, 'utf8'));
  if (!Array.isArray(raw)) return [];
  const seen = new Set();
  const result = [];
  for (const d of raw) {
    if (!d || !d.templateId || seen.has(d.templateId)) continue;
    seen.add(d.templateId);
    const items = Object.keys(d.cards || {})
      .sort()
      .map((guid) => countedGuid(guid, d.cards[guid]));
    const count = items.reduce((n, it) => n + it.count, 0);
    if (count !== 60) continue;
    result.push({
      templateId: String(d.templateId),
      name: String(d.name || d.templateId),
      items,
      metadata: String(d.metadata || '')
    });
  }
  return result;
}

const OUTFIT_IDS = [
  '00000000-0000-4000-8000-000000000003',
  '00000000-0000-4000-8000-000000000004'
];

const STARTER_OUTFITS = [
  {
    Face: 'avatar_m_003-002',
    Eyes: 'eyes_m_001-008',
    Hair: 'hair_m_007-001',
    Tops: 'upper_m_001-015',
    Bottoms: 'lower_m_003-005',
    Shoes: 'shoe_m_004-005'
  },
  {
    Face: 'avatar_f_004-002',
    Eyes: 'eyes_f_001-001',
    Hair: 'hair_f_007-001',
    Tops: 'upper_f_001-007',
    Bottoms: 'lower_f_013-010',
    Shoes: 'shoe_f_010-006'
  }
];

const STARTER_HAIR = {
  r: 0.2235294,
  g: 0.2078431,
  b: 0.1843137,
  id: 'hair_colors_001',
  variant: '002',
  slider: 0.5
};

const STARTER_FRAME = {
  frameR: 0.9882353,
  frameG: 0.9686275,
  frameB: 0.9686275,
  frameSlider: 0,
  lensR: 0.9882353,
  lensG: 0.9686275,
  lensB: 0.9686275,
  lensSlider: 0,
  lensA: 0,
  lensASlider: 0
};

function buildStarterOutfits(avatarCompendium) {
  if (!avatarCompendium || typeof avatarCompendium !== 'object') return [];
  const lookup = new Map();
  for (const [key, guid] of Object.entries(avatarCompendium)) {
    if (typeof guid === 'string') lookup.set(key.toLowerCase(), guid);
  }
  const outfits = [];
  for (let look = 0; look < 2; look++) {
    const items = [];
    for (const itemKey of Object.values(STARTER_OUTFITS[look])) {
      const guid = lookup.get(itemKey.toLowerCase());
      if (guid) items.push(countedGuid(guid, 1));
    }
    const metadata = JSON.stringify({
      tag: 'outfit',
      version: 4,
      look,
      animIntro: 'none',
      animVictory: 'none',
      catchphraseIntro: 'none',
      catchphraseVictory: 'none',
      hair: STARTER_HAIR,
      frame: STARTER_FRAME
    });
    outfits.push({
      id: OUTFIT_IDS[look],
      name: look === 0 ? 'outfit Male' : 'outfit Female',
      items,
      metadata,
      serverAuthoritativeMetadata: '',
      version: 1
    });
  }
  return outfits;
}

module.exports = { countedGuid, loadStarterDecks, buildStarterOutfits, OUTFIT_IDS };

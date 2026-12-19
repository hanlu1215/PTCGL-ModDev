'use strict';

const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

const DEFAULT_PLAYER_PROFILE = {
  activeDeckIDs: {},
  // >= FTUEManager.finalCheckpoint skips the scripted tutorial and goes straight to the menu.
  ftueCheckpoint: 16,
  ftueVersion: 'r41',
  hasRandomizedAvatar: false,
  preferredLocale: 'en'
};

// Fresh accounts start at max trainer prestige/level and with unlimited currencies.
const MAX_CURRENCY = 999999999;

// Initial ranked profile: Master/Arceus league with a normal competitive rating.
const SEASON_ID = 55;
const DEFAULT_RANKED_STATS = {
  season: SEASON_ID,
  exp: 640,
  highestExp: 640,
  wins: 14,
  losses: 6,
  seasonMatches: 20,
  consecutiveWins: 0,
  previousMatchExpDelta: 0,
  competitiveEloDefault: 1500
};

function normalizeRankedStats(raw) {
  const out = Object.assign({}, DEFAULT_RANKED_STATS, raw && typeof raw === 'object' ? raw : {});
  out.season = Number(out.season) || SEASON_ID;
  for (const key of ['exp', 'highestExp', 'wins', 'losses', 'seasonMatches', 'consecutiveWins', 'previousMatchExpDelta', 'competitiveEloDefault']) {
    out[key] = Number(out[key]);
    if (!Number.isFinite(out[key]) || out[key] < 0) out[key] = DEFAULT_RANKED_STATS[key];
  }
  out.competitiveElo = raw && raw.competitiveElo && typeof raw.competitiveElo === 'object' ? raw.competitiveElo : {};
  return out;
}

function safeOwner(owner) {
  const id = String(owner || '').trim();
  if (!/^[A-Za-z0-9_-]{1,64}$/.test(id)) return 'default';
  return id;
}

function parseBigInt(value) {
  if (typeof value === 'bigint') return value;
  if (typeof value === 'number') return BigInt(Math.trunc(value));
  if (typeof value === 'string' && /^-?\d+$/.test(value)) return BigInt(value);
  return 0n;
}

/**
 * Persistent per-account game data (profile keys, user data keys and player collections).
 * Stored as <dataDir>/players/<accountId>.json so data survives server restarts and each
 * registered account keeps its own decks, avatar settings and progress.
 */
class PlayerStore {
  constructor(options = {}) {
    this.dataDir = options.dataDir || '';
    this.playersDir = this.dataDir ? path.join(this.dataDir, 'players') : '';
    this.log = options.log || null;
    this.cache = new Map();
  }

  fileFor(owner) {
    return path.join(this.playersDir, safeOwner(owner) + '.json');
  }

  emptyPlayer(owner) {
    return {
      owner: safeOwner(owner),
      profiles: {
        player: { key: 'player', data: JSON.stringify(DEFAULT_PLAYER_PROFILE), version: 1 }
      },
      userData: {},
      collections: {},
      starterDecksGranted: [],
      starterOutfitsGranted: false,
      ranked: Object.assign({}, DEFAULT_RANKED_STATS, { competitiveElo: {} }),
      createdAt: Date.now(),
      updatedAt: Date.now()
    };
  }

  load(owner) {
    const id = safeOwner(owner);
    if (this.cache.has(id)) return this.cache.get(id);
    let player = null;
    if (this.playersDir) {
      const file = this.fileFor(id);
      try {
        if (fs.existsSync(file)) {
          const raw = JSON.parse(fs.readFileSync(file, 'utf8'));
          player = this.emptyPlayer(id);
          if (raw && typeof raw === 'object') {
            Object.assign(player, raw, { owner: id });
            if (!player.profiles || typeof player.profiles !== 'object') player.profiles = {};
            if (!player.userData || typeof player.userData !== 'object') player.userData = {};
            if (!player.collections || typeof player.collections !== 'object') player.collections = {};
            if (!Array.isArray(player.starterDecksGranted)) player.starterDecksGranted = [];
            player.starterOutfitsGranted = !!player.starterOutfitsGranted;
            player.ranked = normalizeRankedStats(raw.ranked);
          }
        }
      } catch (err) {
        if (this.log) this.log.warn(`player ${id} load failed: ${err.message}`);
      }
    }
    if (!player) player = this.emptyPlayer(id);
    if (!player.profiles.player) {
      player.profiles.player = { key: 'player', data: JSON.stringify(DEFAULT_PLAYER_PROFILE), version: 1 };
    }
    for (const c of Object.values(player.collections)) {
      if (c && Array.isArray(c.items)) {
        c.items = c.items.map((it) => ({
          hi: parseBigInt(it.hi),
          lo: parseBigInt(it.lo),
          count: Number(it.count) || 0
        }));
      }
    }
    this.cache.set(id, player);
    return player;
  }

  save(owner) {
    if (!this.playersDir) return;
    const id = safeOwner(owner);
    const player = this.cache.get(id);
    if (!player) return;
    try {
      fs.mkdirSync(this.playersDir, { recursive: true });
      player.updatedAt = Date.now();
      const out = {
        owner: id,
        profiles: player.profiles,
        userData: player.userData,
        collections: Object.fromEntries(Object.entries(player.collections).map(([cid, c]) => [cid, {
          ...c,
          items: (c.items || []).map((it) => ({
            hi: parseBigInt(it.hi).toString(),
            lo: parseBigInt(it.lo).toString(),
            count: Number(it.count) || 0
          }))
        }])),
        starterDecksGranted: player.starterDecksGranted || [],
        starterOutfitsGranted: !!player.starterOutfitsGranted,
        ranked: player.ranked || normalizeRankedStats(null),
        createdAt: player.createdAt,
        updatedAt: player.updatedAt
      };
      const file = this.fileFor(id);
      const tmp = file + '.tmp';
      fs.writeFileSync(tmp, JSON.stringify(out, null, 2), 'utf8');
      fs.renameSync(tmp, file);
    } catch (err) {
      if (this.log) this.log.warn(`player ${id} save failed: ${err.message}`);
    }
  }

  getProfile(owner, key) {
    const player = this.load(owner);
    if (!player.profiles[key]) {
      player.profiles[key] = {
        key,
        data: key === 'player' ? JSON.stringify(DEFAULT_PLAYER_PROFILE) : '{}',
        version: 1
      };
    }
    return player.profiles[key];
  }

  getAllProfileEntries(owner) {
    const player = this.load(owner);
    this.getProfile(owner, 'player');
    return Object.values(player.profiles).map(({ key, data, version }) => ({ key, data, version }));
  }

  getUserData(owner, key) {
    const player = this.load(owner);
    const entry = player.userData[key];
    if (!entry) return { key, data: Buffer.from('{}', 'utf8'), version: 0 };
    return { key, data: Buffer.from(entry.data || '', 'base64'), version: entry.version || 0 };
  }

  setUserData(owner, key, buffer) {
    const player = this.load(owner);
    const prev = player.userData[key];
    const version = prev ? (prev.version || 0) + 1 : 1;
    player.userData[key] = { data: Buffer.from(buffer).toString('base64'), version };
    this.save(owner);
    return version;
  }

  ensureStarterContent(owner, decks, outfits) {
    const player = this.load(owner);
    let changed = false;
    if (!Array.isArray(player.starterDecksGranted)) player.starterDecksGranted = [];
    for (const deck of decks || []) {
      if (!deck || !deck.templateId || player.starterDecksGranted.includes(deck.templateId)) continue;
      const id = crypto.randomUUID();
      player.collections[id] = {
        id,
        name: deck.name || deck.templateId,
        items: (deck.items || []).map((it) => ({
          hi: parseBigInt(it.hi),
          lo: parseBigInt(it.lo),
          count: Number(it.count) || 0
        })),
        metadata: deck.metadata || '',
        serverAuthoritativeMetadata: '',
        version: 1
      };
      player.starterDecksGranted.push(deck.templateId);
      changed = true;
    }
    if (!player.starterOutfitsGranted) {
      const existingNames = new Set(Object.values(player.collections).map((c) => c && c.name));
      for (const outfit of outfits || []) {
        if (!outfit || !outfit.id || player.collections[outfit.id] || existingNames.has(outfit.name)) continue;
        player.collections[outfit.id] = {
          id: outfit.id,
          name: outfit.name || '',
          items: (outfit.items || []).map((it) => ({
            hi: parseBigInt(it.hi),
            lo: parseBigInt(it.lo),
            count: Number(it.count) || 0
          })),
          metadata: outfit.metadata || '',
          serverAuthoritativeMetadata: outfit.serverAuthoritativeMetadata || '',
          version: 1
        };
      }
      player.starterOutfitsGranted = true;
      changed = true;
    }
    if (changed) this.save(owner);
    return changed;
  }

  getRankedStats(owner) {
    const player = this.load(owner);
    player.ranked = normalizeRankedStats(player.ranked);
    return player.ranked;
  }

  getCollectionsMap(owner) {
    return this.load(owner).collections;
  }

  listCollections(owner) {
    return Object.values(this.getCollectionsMap(owner));
  }

  getCollection(owner, id) {
    return this.getCollectionsMap(owner)[id] || null;
  }

  createCollection(owner, { name, items, metadata }) {
    const map = this.getCollectionsMap(owner);
    const id = crypto.randomUUID();
    const collection = {
      id,
      name: name || '',
      items: items || [],
      metadata: metadata || '',
      serverAuthoritativeMetadata: '',
      version: 1
    };
    map[id] = collection;
    this.save(owner);
    return collection;
  }

  updateCollection(owner, { collectionId, name, items, metadata }) {
    const map = this.getCollectionsMap(owner);
    const existing = map[collectionId];
    const next = {
      id: collectionId,
      name: name || '',
      items: items || [],
      metadata: metadata || '',
      serverAuthoritativeMetadata: existing ? existing.serverAuthoritativeMetadata || '' : '',
      version: existing ? existing.version + 1 : 1
    };
    map[collectionId] = next;
    this.save(owner);
    return next;
  }

  deleteCollection(owner, id) {
    const map = this.getCollectionsMap(owner);
    const existed = !!map[id];
    if (existed) {
      delete map[id];
      this.save(owner);
    }
    return existed;
  }
}

module.exports = { PlayerStore, DEFAULT_PLAYER_PROFILE, DEFAULT_RANKED_STATS, MAX_CURRENCY, safeOwner };

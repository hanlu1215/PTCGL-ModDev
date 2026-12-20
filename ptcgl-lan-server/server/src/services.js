'use strict';

const fs = require('fs');
const crypto = require('crypto');
const nodePath = require('path');
const { readBody, sendJson, sendJsonExact, sendText, getBearer } = require('./http-util');
const {
  readTableStrings,
  readTableStringField,
  readTableStringVector,
  decodeConfigGetMultipleIds,
  decodeCreateCollectionRequest,
  decodeUpdateCollectionRequest,
  jsonStringifyExact
} = require('./flatbuffer-util');
const { decodeJwtPayload } = require('./sdk-auth');
const { PlayerStore, MAX_CURRENCY } = require('./player-store');
const { countedGuid, loadStarterDecks, buildStarterOutfits } = require('./starter-content');

const MAX_CURRENCY_STACKS = ['SoftCurrency', 'HardCurrency', 'TradeCurrency', 'IAP', 'Item', 'Key', 'TokenCurrency']
  .map((name) => ({ currencyId: 0, name, version: 0, quantity: MAX_CURRENCY }));
const NEW_ACCOUNT_CURRENCY_STACKS = MAX_CURRENCY_STACKS
  .map((stack) => Object.assign({}, stack, { quantity: 0 }));
const DEFAULT_SUPER_ACCOUNTS = ['hanlu1215'];

// Max trainer level: PrestigeLevelData has tiers 0..9 (MaxPrestigeTier = 9), LevelCap = 100.
const MAX_PRESTIGE_TIER = 9;
const MAX_PLAYER_LEVEL = 100;

/**
 * Service directory / routing / content placeholders.
 *
 * Client contract observed in Quaxly.PartyConnector:
 *  - services.json: { cdn, api, account } base URLs (https outside loopback).
 *  - routing: POST {api}/user/v1/external/routing/route -> JSON {host, serviceGroup,
 *    apiEndpoint, socketEndpoint, region}. Client rejects pokemon.com hosts and requires
 *    apiEndpoint same-origin with the services.json api base.
 *  - GameSettings: {cdn}/rainier/GameSettings/<version>/GameSettings.json -> {"data":{...}}.
 */
function createServicesHandler(store, config, log, capture, sdkAuth, social, party) {
  const rainierDataDir = config.rainierDataDir ? nodePath.resolve(config.rainierDataDir) : '';
  const cardDefinitionsDir = rainierDataDir ? nodePath.join(rainierDataDir, 'card-carddefinitions') : '';
  function cardDefinitionsAvailable() {
    try { return !!cardDefinitionsDir && fs.existsSync(cardDefinitionsDir); } catch { return false; }
  }
  function extractCardIdsFromQuery(raw) {
    const ids = [];
    const seen = new Set();
    if (!Buffer.isBuffer(raw) || raw.length === 0) return ids;
    const text = raw.toString('latin1');
    const re = /[a-z0-9][a-z0-9-]{1,24}_[a-z0-9][a-z0-9_-]{0,40}/g;
    let m;
    while ((m = re.exec(text)) !== null) {
      const id = m[0];
      if (id.length > 200 || seen.has(id)) continue;
      seen.add(id);
      ids.push(id);
    }
    return ids;
  }
  function readCardDataResponse(raw) {
    const INVALID = { error: 34103, message: 'Invalid cardIDs requested', cardData: '[]' };
    const ids = extractCardIdsFromQuery(raw);
    if (ids.length === 0) return INVALID;
    const definitions = [];
    for (const id of ids) {
      const m = /^([a-z0-9-]+)_[a-z0-9_-]+$/.exec(id);
      if (!m || id.length > 200) return INVALID;
      const file = nodePath.join(cardDefinitionsDir, m[1], id + '.json');
      try {
        const rawDef = fs.readFileSync(file, 'utf8');
        const parsed = JSON.parse(rawDef);
        if (!parsed || parsed.cardSourceID !== id) return INVALID;
        definitions.push(rawDef.trim());
      } catch (err) {
        if (err && err.code === 'ENOENT') return INVALID;
        throw err;
      }
    }
    return { error: 0, message: null, cardData: '[' + definitions.join(',') + ']' };
  }
  let cachedGameDataBase = null;
  function gameDataBase() {
    if (cachedGameDataBase !== null) return cachedGameDataBase;
    const realFile = rainierDataDir ? nodePath.join(rainierDataDir, 'game-data', 'Standard.json') : '';
    try {
      if (realFile && fs.existsSync(realFile)) {
        const raw = fs.readFileSync(realFile, 'utf8');
        const parsed = JSON.parse(raw);
        if (parsed && Array.isArray(parsed.gameRules) && Array.isArray(parsed.gameActions)) {
          cachedGameDataBase = raw;
          if (log) log.info('game data loaded from rainier-data/game-data/Standard.json (' + parsed.gameRules.length + ' rules, ' + parsed.gameActions.length + ' actions)');
          return cachedGameDataBase;
        }
      }
    } catch (err) {
      if (log) log.warn('rainier-data game-data unavailable, using seed: ' + (err && err.message ? err.message : err));
    }
    try {
      cachedGameDataBase = fs.readFileSync(nodePath.join(__dirname, '..', 'seed', 'game-data-base.json'), 'utf8');
    } catch (err) {
      if (log) log.warn('game-data-base.json unavailable: ' + (err && err.message ? err.message : err));
      cachedGameDataBase = JSON.stringify({ gameRules: [], gameActions: [] });
    }
    return cachedGameDataBase;
  }

  const superAccountNames = new Set(
    (Array.isArray(config.superAccounts) && config.superAccounts.length ? config.superAccounts : DEFAULT_SUPER_ACCOUNTS)
      .map((name) => String(name || '').trim().toLowerCase())
      .filter(Boolean)
  );
  function isSuperAccount(owner) {
    const id = String(owner || '').trim();
    if (!id) return false;
    if (superAccountNames.has(id.toLowerCase())) return true;
    const user = store && store.findUserById ? store.findUserById(id) : null;
    if (!user) return false;
    const username = String(user.username || '').trim().toLowerCase();
    return superAccountNames.has(username);
  }
  function currencyStacksFor(owner) {
    return isSuperAccount(owner) ? MAX_CURRENCY_STACKS : NEW_ACCOUNT_CURRENCY_STACKS;
  }
  function prestigeQueryResult(owner) {
    if (isSuperAccount(owner)) {
      return {
        error: 0,
        message: null,
        CurrentPrestigeTier: MAX_PRESTIGE_TIER,
        PendingPrestigeTier: 0,
        CurrentLevel: MAX_PLAYER_LEVEL,
        PendingLevel: 0,
        CurrentPrestigeExperience: 0,
        PendingPrestigeExperience: 0,
        CurrentLevelExperience: 0,
        PendingLevelExperience: 0,
        TotalExperience: 0,
        CurrentMatchExperience: 0,
        PendingMatchExperience: 0,
        PreviousMatchExperience: 0,
        NewRewards: {},
        currencyGranted: {}
      };
    }
    return {
      error: 0,
      message: null,
      CurrentPrestigeTier: 0,
      PendingPrestigeTier: 0,
      CurrentLevel: 1,
      PendingLevel: 0,
      CurrentPrestigeExperience: 0,
      PendingPrestigeExperience: 0,
      CurrentLevelExperience: 0,
      PendingLevelExperience: 0,
      TotalExperience: 0,
      CurrentMatchExperience: 0,
      PendingMatchExperience: 0,
      PreviousMatchExperience: 0,
      NewRewards: {},
      currencyGranted: {}
    };
  }
  const players = new PlayerStore({ dataDir: config.dataDir, log, isSuperAccount });
  let cachedStarterDecks = null;
  let cachedStarterOutfits = null;
  function starterDecks() {
    if (cachedStarterDecks === null) {
      try { cachedStarterDecks = loadStarterDecks(); } catch (err) {
        cachedStarterDecks = [];
        if (log) log.warn('starter decks unavailable: ' + (err && err.message ? err.message : err));
      }
    }
    return cachedStarterDecks;
  }
  function starterOutfits() {
    if (cachedStarterOutfits === null) {
      try {
        const doc = readCachedDoc('avatar-compendium_0.0');
        const raw = doc && doc.keys && doc.keys.compendium && doc.keys.compendium.contentString;
        const compendium = raw ? JSON.parse(raw) : null;
        cachedStarterOutfits = buildStarterOutfits(compendium);
      } catch (err) {
        cachedStarterOutfits = [];
        if (log) log.warn('starter outfits unavailable: ' + (err && err.message ? err.message : err));
      }
    }
    return cachedStarterOutfits;
  }
  function ensureStarterContent(owner) {
    if (!owner || owner === 'default') return;
    try { players.ensureStarterContent(owner, starterDecks(), starterOutfits()); } catch (err) {
      if (log) log.warn('starter content grant failed for ' + owner + ': ' + (err && err.message ? err.message : err));
    }
  }
  let cachedInventory = null;
  function inventoryPayload() {
    if (cachedInventory) return cachedInventory;
    const dir = config.configCacheDir || nodePath.join(config.dataDir, 'config-cache');
    const items = [];
    const seen = new Set();
    const addCompendium = (docId, count) => {
      try {
        const doc = readCachedDoc(docId);
        const raw = doc && doc.keys && doc.keys.compendium && doc.keys.compendium.contentString;
        if (!raw) return;
        const map = JSON.parse(raw);
        if (!map || typeof map !== 'object') return;
        for (const guid of Object.values(map)) {
          if (typeof guid !== 'string') continue;
          let item;
          try { item = countedGuid(guid, count); } catch { continue; }
          const key = item.hi.toString() + ':' + item.lo.toString();
          if (seen.has(key)) continue;
          seen.add(key);
          items.push({ hi: item.hi, lo: item.lo, count });
        }
      } catch (err) {
        if (log) log.warn('inventory compendium ' + docId + ' failed: ' + (err && err.message ? err.message : err));
      }
    };
    const manifestDoc = readCachedDoc('set-manifest_0.0');
    let sets = [];
    try {
      const raw = manifestDoc && manifestDoc.keys && manifestDoc.keys.manifest && manifestDoc.keys.manifest.contentString;
      if (raw) sets = JSON.parse(raw).sets || [];
    } catch { /* ignore */ }
    if (!Array.isArray(sets) || sets.length === 0) {
      try {
        sets = fs.readdirSync(dir)
          .filter((f) => f.endsWith('-compendium_0.0.json'))
          .map((f) => f.slice(0, -'-compendium_0.0.json'.length))
          .filter((s) => !['avatar', 'booster', 'deck-customization', 'battle-box'].includes(s));
      } catch { sets = []; }
    }
    // Every card in every set (4 copies for deck building) plus all avatar items and
    // deck customization items (deck boxes / sleeves / coins). Do NOT include booster
    // or battle-box inventory items: older master-booster entries make the client
    // request booster-master-* config documents that are absent from the seed cache
    // and can stall the main-menu loading screen.
    for (const set of sets) addCompendium(set + '-compendium_0.0', 4);
    addCompendium('avatar-compendium_0.0', 1);
    addCompendium('deck-customization-compendium_0.0', 1);
    const version = crypto.createHash('sha256').update(jsonStringifyExact(items)).digest().readUIntBE(0, 6);
    cachedInventory = { items, version };
    if (log) log.info('inventory built: ' + items.length + ' items, version=' + version);
    return cachedInventory;
  }
  function ownerFor(req) {
    let owner = 'default';
    const tok = getBearer(req);
    if (tok) {
      const jwt = decodeJwtPayload(tok);
      if (jwt && jwt.sub) owner = jwt.sub;
      else {
        try {
          const profile = store && store.profileForAccess ? store.profileForAccess(tok) : null;
          if (profile && profile.id) owner = profile.id;
        } catch { /* ignore */ }
      }
    }
    ensureStarterContent(owner);
    return owner;
  }
  const GAME_MODE_NAMES = {
    0: 'NONE',
    1: 'Base',
    2: 'Standard',
    3: 'Speed',
    4: 'Debug',
    6: 'Expanded',
    7: 'TrainerTrials',
    8: 'BuildAndBattle'
  };
  const ALL_DECK_MODES = ['Standard', 'Expanded', 'TrainerTrials', 'BuildAndBattle'];
  function profileResponseFields(owner) {
    const { data } = players.getPlayerProfileData(owner);
    return {
      ftueVersion: typeof data.ftueVersion === 'string' && data.ftueVersion ? data.ftueVersion : 'r41',
      ftueCheckpoint: Number.isFinite(Number(data.ftueCheckpoint)) ? Number(data.ftueCheckpoint) : 16,
      preferredLocale: typeof data.preferredLocale === 'string' && data.preferredLocale ? data.preferredLocale : 'en',
      hasRandomizedAvatar: !!data.hasRandomizedAvatar,
      activeDeckIDs: Object.assign({}, data.activeDeckIDs || {})
    };
  }
  function setActiveDeck(owner, modeRaw, deckId) {
    const mode = GAME_MODE_NAMES[Number(modeRaw)] || (typeof modeRaw === 'string' ? modeRaw : '');
    const current = Object.assign({}, players.getPlayerProfileData(owner).data.activeDeckIDs || {});
    if (deckId) {
      if (mode === 'NONE') {
        for (const m of ALL_DECK_MODES) current[m] = deckId;
      } else if (mode) {
        current[mode] = deckId;
      }
    } else if (mode === 'NONE') {
      for (const key of Object.keys(current)) delete current[key];
    } else if (mode) {
      delete current[mode];
    }
    players.updatePlayerProfileData(owner, { activeDeckIDs: current });
    return Object.assign({ error: 0, message: null }, profileResponseFields(owner));
  }
  function parseQueryRequest(raw) {
    let queryId = '';
    let context = null;
    if (Buffer.isBuffer(raw) && raw.length) {
      const fields = readTableStrings(raw);
      queryId = fields[0] || '';
      if (fields[1]) {
        try { context = JSON.parse(fields[1]); } catch { /* not JSON */ }
      }
      const text = raw.toString('utf8').trimStart();
      if (text.startsWith('{')) {
        try {
          const j = JSON.parse(text);
          if (typeof j.queryId === 'string') queryId = j.queryId;
          if (j.gameContext !== undefined) {
            context = typeof j.gameContext === 'string' ? JSON.parse(j.gameContext) : j.gameContext;
          }
        } catch { /* ignore */ }
      }
    }
    return { queryId, context };
  }
  function collectionResponse(c) {
    return {
      collectionId: c.id,
      name: c.name || '',
      items: (c.items || []).map((it) => ({ hi: it.hi, lo: it.lo, count: it.count })),
      metadata: c.metadata || '',
      serverAuthoritativeMetadata: c.serverAuthoritativeMetadata || '',
      version: c.version
    };
  }
  function readCachedDoc(docId) {
    const cacheDir = config.configCacheDir || nodePath.join(config.dataDir, 'config-cache');
    const candidates = [nodePath.join(cacheDir, docId + '.json'), nodePath.join(cacheDir, docId)];
    for (const f of candidates) {
      try { if (fs.existsSync(f)) return JSON.parse(fs.readFileSync(f, 'utf8')); } catch { /* ignore */ }
    }
    return null;
  }

  // Current official Battle Pass ("ME6 Battle Pass"). Super accounts get it fully maxed with
  // all welcome / starter-gift popups suppressed; standard accounts start fresh at level 1.
  const ACTIVE_EXPANSION_CHALLENGE_ID = 'me6-expansionchallenge_0.0';
  function expansionProfileData(owner) {
    if (!isSuperAccount(owner)) {
      return {
        currentExpansionChallengeId: ACTIVE_EXPANSION_CHALLENGE_ID,
        welcomeSeen: true,
        expansionChallengeTotalXP: 0,
        expansionChallengePendingMatchXP: 0,
        expansionChallengePreviousMatchXP: 0,
        xpPerLevel: 1000,
        currentLevel: 1,
        tierProgressByExpansionId: {
          [ACTIVE_EXPANSION_CHALLENGE_ID]: {
            currentUnlockedTier: 0,
            claimedFreeTier: 0,
            hasProExpansion: false,
            claimedPaidTier: 0,
            // Non-empty so ExpansionChallengeSeasonalStarterGiftOverlay never pops up
            // "accept gift" for new accounts.
            claimedStarterGiftId: 'bp_me6_deck_megarayquaza_basic'
          }
        }
      };
    }
    return {
      currentExpansionChallengeId: ACTIVE_EXPANSION_CHALLENGE_ID,
      welcomeSeen: true,
      expansionChallengeTotalXP: 100000,
      expansionChallengePendingMatchXP: 0,
      expansionChallengePreviousMatchXP: 0,
      xpPerLevel: 1000,
      currentLevel: 100,
      tierProgressByExpansionId: {
        [ACTIVE_EXPANSION_CHALLENGE_ID]: {
          currentUnlockedTier: 100,
          claimedFreeTier: 100,
          hasProExpansion: true,
          claimedPaidTier: 100,
          claimedStarterGiftId: 'bp_me6_deck_megarayquaza_basic'
        }
      }
    };
  }

  const FALLBACK_GIFT_IDS = ['rain_r44_cpn26-16_popup_commevent_gift_bundle'];
  let cachedGiftIds = null;
  function allGiftIds() {
    if (cachedGiftIds) return cachedGiftIds;
    const ids = new Set();
    try {
      const doc = readCachedDoc('gifts_0.0');
      const raw = doc && doc.keys && doc.keys.gifts && doc.keys.gifts.contentString;
      if (raw) {
        const cfg = JSON.parse(raw);
        const gifts = cfg && cfg.giftSetConfigData && cfg.giftSetConfigData.gifts;
        if (Array.isArray(gifts)) for (const g of gifts) if (g && g.itemSetName) ids.add(g.itemSetName);
      }
    } catch { /* ignore */ }
    if (ids.size === 0) for (const id of FALLBACK_GIFT_IDS) ids.add(id);
    cachedGiftIds = [...ids];
    return cachedGiftIds;
  }
  function claimedGiftsProfile(entry) {
    return {
      key: 'gifts',
      data: JSON.stringify({ claimedGiftValues_V_1_0: allGiftIds() }),
      version: entry ? entry.version : 1
    };
  }

  // Test-deck ("测试卡组") AI opponents: randomize among current strong meta decks
  // instead of always using the first ai-decks entry. The pool combines the 14 official
  // AI decks with current Battle Pass / starter strong decks (ME1..ME6 plus classic SV
  // archetypes). Every offline test match asks for new AI customizations, so each match
  // gets a new random deck.
  const AI_CURRENT_BP_DECK_IDS = new Set([
    'bp_me1_deck_megalucarioex',
    'bp_me1_deck_megagardevoirex',
    'bp_me2_deck_megacharizardxex_basic',
    'bp_me2_deck_megasharpedoex_premium',
    'bp_me2-5_deck_megadragoniteex_basic',
    'bp_me2-5_deck_megameganiumex_premium',
    'me2-5_deck_megalucarioex',
    'bp_me3_deck_megazygardeex_basic',
    'bp_me3_deck_decidueyeex_premium',
    'bp_me4_deck_megagreninjaex_basic',
    'bp_me4_deck_megafloetteex_premium',
    'bp_me5_deck_megadarkraiex_basic',
    'bp_me5_deck_megachandelureex_premium',
    'bp_me5-5_deck_mewex_basic',
    'bp_me5-5_deck_sylveonex_premium',
    'bp_me6_deck_megarayquaza_basic',
    'bp_me6_deck_megamalamar_premium',
    'bp_sv10-5_deck_zekromex',
    'bp_sv10-5_deck_reshiramex',
    'wcs_sv10-5_deck_jellicentex'
  ]);
  const AI_CLASSIC_SV_DECK_IDS = new Set([
    'sv_deck_gardevoirex',
    'sv_deck_charizardex',
    'sv_deck_dragapultex'
  ]);
  const AI_DECK_SOURCES = [
    { docId: 'ai-decks_0.0', ids: null },
    { docId: 'me-battle-decks_0.0', ids: null },
    { docId: 'bp-decks_0.0', ids: AI_CURRENT_BP_DECK_IDS },
    { docId: 'sv-battle-decks_0.0', ids: AI_CLASSIC_SV_DECK_IDS }
  ];
  const FALLBACK_AI_DECK = { id: 'lan_ai_deck', cards: { 'sve_1': 60 } };
  let cachedAiDeckPool = null;

  function buildAiDeckPool() {
    const pool = [];
    const seen = new Set();
    for (const source of AI_DECK_SOURCES) {
      try {
        const doc = readCachedDoc(source.docId);
        const raw = doc && doc.keys && doc.keys.decks && doc.keys.decks.contentString;
        if (!raw) continue;
        const decks = JSON.parse(raw);
        if (!Array.isArray(decks)) continue;
        for (const deck of decks) {
          if (!deck || typeof deck.id !== 'string' || !deck.cards || typeof deck.cards !== 'object') continue;
          if (source.ids && !source.ids.has(deck.id)) continue;
          if (seen.has(deck.id)) continue;
          const total = Object.values(deck.cards).reduce((sum, n) => sum + (Number.isFinite(Number(n)) ? Number(n) : 0), 0);
          if (total !== 60) continue;
          seen.add(deck.id);
          pool.push(deck);
        }
      } catch (err) {
        if (log) log.warn(`AI deck source ${source.docId} failed: ${err.message}`);
      }
    }
    if (pool.length === 0) pool.push(FALLBACK_AI_DECK);
    return pool;
  }

  function getAiDeckPool() {
    if (!cachedAiDeckPool || cachedAiDeckPool.length === 0) {
      cachedAiDeckPool = buildAiDeckPool();
      if (log) log.info(`AI deck pool built: ${cachedAiDeckPool.length} strong decks`);
    }
    return cachedAiDeckPool;
  }

  function aiDeckInfo(deck) {
    return {
      cards: deck.cards || {},
      deckName: deck.id || 'LAN AI Deck',
      deckDefinitionID: deck.id || '',
      deckBox: deck.deckBoxId || '',
      coin: deck.coinId || '',
      sleeve: deck.sleeveId || '',
      starred: false,
      starredExpanded: false,
      starredCustomMatch: false,
      valid: true,
      validExpanded: true,
      validCustomMatch: true,
      validBuildAndBattle: true,
      id: ''
    };
  }

  function getAiCustomization() {
    const pool = getAiDeckPool();
    const deck = pool[crypto.randomInt(pool.length)];
    if (log) log.info(`AI test-deck selected random deck: ${deck.id} (pool=${pool.length})`);
    return {
      deckInfo: aiDeckInfo(deck),
      outfit: { customizations: {}, id: '', look: 0 },
      name: 'AI',
      matchTime: 1500,
      useAutoSelect: true,
      useMatchTimer: false,
      useOperationTimer: false,
      gameplayType: 7,
      gameMode: 0,
      matchMode: 1
    };
  }

  let cachedSeasonPrizeIds = null;
  function currentSeasonPrizeIds() {
    if (cachedSeasonPrizeIds) return cachedSeasonPrizeIds;
    const ids = new Set();
    try {
      const cur = readCachedDoc('season_current_0.0');
      const curJson = cur && cur.keys && cur.keys.season && cur.keys.season.contentString;
      const seasonId = curJson ? JSON.parse(curJson).seasonID : null;
      if (seasonId !== null && seasonId !== undefined) {
        const sid = Number(seasonId);
        const doc = readCachedDoc(`season_${String(sid).padStart(4, '0')}_0.2`);
        const raw = doc && doc.keys && doc.keys['season' + sid] && doc.keys['season' + sid].contentString;
        if (raw) {
          const season = JSON.parse(raw);
          const rewards = season.seasonRewardsConfigContent && season.seasonRewardsConfigContent.seasonRewards;
          if (rewards) {
            for (const list of Object.values(rewards)) {
              for (const prize of (list || [])) {
                if (prize && prize.prizeID) ids.add(prize.prizeID);
              }
            }
          }
        }
      }
    } catch { /* ignore */ }
    cachedSeasonPrizeIds = [...ids];
    return cachedSeasonPrizeIds;
  }

  function loadConfigDocument(docId) {
    let revision = '1';
    const data = {};
    const cacheDir = config.configCacheDir || nodePath.join(config.dataDir, 'config-cache');
    const candidates = [nodePath.join(cacheDir, docId + '.json'), nodePath.join(cacheDir, docId)];
    let loaded = null;
    for (const f of candidates) {
      try { if (fs.existsSync(f)) { loaded = JSON.parse(fs.readFileSync(f, 'utf8')); break; } } catch { /* ignore */ }
    }
    if (loaded) {
      revision = String(loaded.revision || '1');
      const src = loaded.data || loaded.keys || {};
      for (const [k, v] of Object.entries(src)) {
        if (v && typeof v === 'object') {
          data[k] = {
            contentType: v.contentType || 'application/json',
            contentString: v.contentString !== undefined ? v.contentString : (v.contentBinary ? null : JSON.stringify(v)),
            contentBinary: v.contentBinary || null
          };
        } else {
          data[k] = { contentType: 'application/json', contentString: typeof v === 'string' ? v : JSON.stringify(v), contentBinary: null };
        }
      }
    }
    // Suppress event / news popups on the LAN server while keeping the document shape valid.
    if (docId === 'news_0.0') {
      data.news = {
        contentType: 'application/json',
        contentString: JSON.stringify({ news_id: 'lan-disabled', overflow_label_id: '', overflow_banner_id: '', news_pages: [] }),
        contentBinary: null
      };
      revision = revision.replace(/(?:-lan1)+$/, '') + '-lan1';
    }
    // Event gift popup (Malamar surprise gift etc.): keep the document valid with no
    // available gifts and bump the revision so the client drops its cached copy.
    if (docId === 'gifts_0.0') {
      allGiftIds();
      data.gifts = {
        contentType: 'application/json',
        contentString: JSON.stringify({ giftSetConfigData: { gifts: [] } }),
        contentBinary: null
      };
      revision = revision.replace(/(?:-lan1)+$/, '') + '-lan1';
    }
    // Disable all scheduled inbox / event messages.
    if (docId === 'inbox-messages-schedule_0.0') {
      data.schedule = {
        contentType: 'application/json',
        contentString: JSON.stringify({ AMode: [], BMode: [] }),
        contentBinary: null
      };
      revision = revision.replace(/(?:-lan1)+$/, '') + '-lan1';
    }
    // Mainland-China (简中) Standard format regulation marks: G/H/I/J (as of 2026-11-16).
    // The official international rules doc only allows H/I/J; add G while keeping the
    // base energy / special-exception allowlist intact.
    if (docId.startsWith('rules-standard-') && data.rules && data.rules.contentString) {
      try {
        const rules = JSON.parse(data.rules.contentString);
        const query = typeof rules.validCardsForFormatQuery === 'string' ? rules.validCardsForFormatQuery : '';
        if (query.includes("[Regulations symbol] like 'G'") || query.includes("[Regulations symbol] like 'H'")) {
          if (!query.includes("[Regulations symbol] like 'G'")) {
            rules.validCardsForFormatQuery = query.replace(
              "[Regulations symbol] like 'H'",
              "[Regulations symbol] like 'G' OR [Regulations symbol] like 'H'"
            );
            data.rules.contentString = JSON.stringify(rules);
            if (log) log.info(`config document ${docId}: added regulation mark G for 简中 Standard`);
          }
          revision = revision.replace(/(?:-lan1)+$/, '') + '-lan1';
        }
      } catch { /* keep original doc on parse error */ }
    }
    return { id: docId, revision, data, _loaded: !!loaded };
  }

  return async function handleServices(req, res, url) {
    const path = url.pathname;

    if (path === '/services.json' && req.method === 'GET') {
      sendJson(res, 200, {
        cdn: config.publicUrl + '/cdn/',
        api: config.publicUrl + '/api/',
        account: config.publicUrl + '/'
      });
      return true;
    }

    if (path === '/health' || path === '/api/health') {
      sendJson(res, 200, {
        ok: true,
        service: 'ptcgl-lan-server',
        version: config.version,
        phase: 'phase-1',
        partyId: config.partyId,
        publicUrl: config.publicUrl,
        stats: store.stats()
      });
      return true;
    }

    if (path === '/api/lan/info' && req.method === 'GET') {
      sendJson(res, 200, {
        name: config.serverName,
        partyId: config.partyId,
        servicesUrl: config.publicUrl + '/services.json',
        websocketUrl: config.wsPublicUrl + '/ws',
        httpBase: config.publicUrl,
        cardDefinitionsAvailable: cardDefinitionsAvailable(),
        friendBattleAvailable: !!(party && typeof party.isAvailable === 'function' && party.isAvailable())
      });
      return true;
    }

    if (path.endsWith('/user/v1/external/routing/route')) {
      // The real client may send a FlatBuffers or JSON QueryRouteRequest; the body is
      // logged for protocol capture and a route pointing back at this LAN server is returned.
      const raw = await readBody(req, 256 * 1024);
      if (log) log.info('routing request (' + raw.length + ' bytes) -> api=' + config.publicUrl + '/api/ ws=' + config.wsPublicUrl + '/ws');
      const apiBase = config.publicUrl + '/api/';
      sendJson(res, 200, {
        host: config.serverName,
        serviceGroup: config.serviceGroup,
        apiEndpoint: apiBase,
        socketEndpoint: config.wsPublicUrl + '/ws',
        region: config.region
      });
      return true;
    }

    if (path.startsWith('/cdn/rainier/GameSettings/') && path.endsWith('/GameSettings.json') && req.method === 'GET') {
      if (log) log.info('GameSettings requested ' + path);
      // Minimal GameSettings document. contentpath must be an absolute http(s) URL:
      // Quaxly's ContentBase() throws "PartyBar GameSettings returned an invalid asset
      // base URL." (manager error 10056) when it is relative or empty.
      // The client appends "<dateBucket>/<manifest|bundle>" to this base, so it must
      // include the full "rainier/Content/StandaloneWindows64/<appDisplayVersion>/"
      // path (matching the official GameSettings windowsplayer_contentpath). Using
      // just "/cdn/" makes every manifest/asset-bundle request 404 (FXManager then
      // throws a NullReferenceException and startup fails with error 10099).
      const displayVersion = String(config.gameVersion || '1.45.1').split('.').slice(0, 3).join('.');
      const cdn = config.publicUrl + '/cdn/rainier/Content/StandaloneWindows64/' + displayVersion + '/';
      sendJson(res, 200, {
        data: {
          contentpath: cdn,
          windowsplayer_contentpath: cdn,
          osxplayer_contentpath: cdn,
          android_contentpath: cdn,
          iphoneplayer_contentpath: cdn,
          'localization-load-method': 'gzip',
          env_redirect_enabled: 'false',
          service_group: config.serviceGroup,
          legal_editdate: '',
          legal_path: ''
        }
      });
      return true;
    }

    if (path.startsWith('/cdn/')) {
      // Content (localization gzip tables, asset bundles, ...) is served by content.js
      // before this handler is reached; this fallback keeps unknown /cdn/ paths explicit.
      sendText(res, 404, 'Not found in LAN content mirror.');
      return true;
    }

    if (path.endsWith('/config/v1/external/configdocument/getMultiple') && req.method === 'POST') {
      const raw = await readBody(req, 512 * 1024).catch(() => Buffer.alloc(0));
      const ids = decodeConfigGetMultipleIds(raw);
      const documents = {};
      for (const docId of ids) {
        const doc = loadConfigDocument(docId);
        if (doc) documents[docId] = doc;
      }
      if (log) log.info('config documents batch ' + JSON.stringify(ids) + ' -> ' + Object.keys(documents).length + ' docs');
      sendJson(res, 200, { documents });
      return true;
    }

    if (path.endsWith('/config/v1/external/configdocument/get') && req.method === 'POST') {
      const raw = await readBody(req, 256 * 1024).catch(() => Buffer.alloc(0));
      let docId = '';
      const rawText = raw.length ? raw.toString('utf8').trimStart() : '';
      if (rawText.startsWith('{')) {
        try { const j = JSON.parse(rawText); docId = j.id || j.docId || j.documentId || ''; } catch { /* ignore */ }
      }
      if (!docId) {
        const fields = raw.length ? readTableStrings(raw) : [];
        docId = fields[0] || '';
      }
      const doc = loadConfigDocument(docId);
      const loaded = doc._loaded;
      delete doc._loaded;
      if (!/^[A-Za-z0-9._-]+$/.test(docId)) {
        if (log) log.warn('config document request with unexpected id, raw hex=' + raw.subarray(0, 64).toString('hex'));
      }
      if (log) log.info(`config document ${docId} -> ${loaded ? 'cache:' + Object.keys(doc.data).length + ' keys rev ' + doc.revision : 'EMPTY (no cached file)'}`);
      sendJson(res, 200, doc);
      return true;
    }

    if (path.includes('/commerce/v1/external/collections/') && req.method === 'POST') {
      const raw = await readBody(req, 1024 * 1024).catch(() => Buffer.alloc(0));
      const owner = ownerFor(req);
      const all = () => players.listCollections(owner);
      if (path.endsWith('/collections/create')) {
        const reqData = decodeCreateCollectionRequest(raw);
        const next = players.createCollection(owner, reqData);
        if (log) log.info(`collections create (${owner}) -> ${next.id} name=${next.name} items=${next.items.length}`);
        sendJson(res, 200, { collectionId: next.id });
        return true;
      }
      if (path.endsWith('/collections/update')) {
        const reqData = decodeUpdateCollectionRequest(raw);
        const next = players.updateCollection(owner, reqData);
        if (log) log.info(`collections update (${owner}) -> ${next.id} name=${next.name} items=${next.items.length} v${next.version}`);
        sendJson(res, 200, { collectionId: next.id });
        return true;
      }
      if (path.endsWith('/collections/delete')) {
        const id = readTableStringField(raw, 0);
        players.deleteCollection(owner, id);
        if (log) log.info(`collections delete (${owner}) -> ${id}`);
        sendJson(res, 200, { collectionId: id });
        return true;
      }
      if (path.endsWith('/collections/get')) {
        const id = readTableStringField(raw, 0);
        const c = players.getCollection(owner, id);
        if (!c) {
          if (log) log.info(`collections get (${owner}) -> ${id} NOT FOUND`);
          sendJson(res, 404, { code: 'NOT_FOUND', message: 'collection not found' });
          return true;
        }
        if (log) log.info(`collections get (${owner}) -> ${id}`);
        sendJsonExact(res, 200, jsonStringifyExact(collectionResponse(c)));
        return true;
      }
      if (path.endsWith('/collections/onlyUpdated') || path.endsWith('/collections/all')) {
        const list = all().map(collectionResponse);
        if (log) log.info(`collections ${path.endsWith('/all') ? 'all' : 'onlyUpdated'} (${owner}) -> ${list.length} collections`);
        sendJsonExact(res, 200, jsonStringifyExact({ collections: list }));
        return true;
      }
      if (path.endsWith('/collections/list')) {
        const list = all().map((c) => ({
          collectionId: c.id,
          name: c.name,
          metadata: c.metadata,
          serverAuthoritativeMetadata: c.serverAuthoritativeMetadata
        }));
        sendJson(res, 200, { collections: list });
        return true;
      }
      if (path.endsWith('/collections/batch')) {
        const ids = readTableStringVector(raw, 0);
        const list = ids.map((id) => players.getCollection(owner, id)).filter(Boolean).map(collectionResponse);
        sendJsonExact(res, 200, jsonStringifyExact({ collections: list }));
        return true;
      }
      const list = all().map(collectionResponse);
      if (log) log.info('collections API ' + path.slice(path.indexOf('/commerce/')) + ' (' + raw.length + ' bytes) -> ' + list.length);
      sendJsonExact(res, 200, jsonStringifyExact({ collections: list }));
      return true;
    }

    if (path.includes('/commerce/v1/external/shop/offerings/batch_purchase_counts') && req.method === 'POST') {
      await readBody(req, 256 * 1024).catch(() => Buffer.alloc(0));
      sendJson(res, 200, { purchaseCounts: [] });
      return true;
    }

    if (path.includes('/commerce/v1/external/tcgo/getStatus') && req.method === 'POST') {
      await readBody(req, 64 * 1024).catch(() => Buffer.alloc(0));
      sendJson(res, 200, { status: 0, migrationInvoiceIds: [] });
      return true;
    }

    if (path.includes('/commerce/v1/external/carddex/getCardDexData') && req.method === 'POST') {
      await readBody(req, 64 * 1024).catch(() => Buffer.alloc(0));
      sendJson(res, 200, { CardIdToDataDictionary: {} });
      return true;
    }

    if (path.includes('/commerce/v1/external/carddex/setCardDexViewed') && req.method === 'POST') {
      await readBody(req, 64 * 1024).catch(() => Buffer.alloc(0));
      sendJson(res, 200, {});
      return true;
    }

    if (path.includes('/user/v1/external/friend/') && req.method === 'POST') {
      const raw = await readBody(req, 128 * 1024).catch(() => Buffer.alloc(0));
      const rawText = raw.length ? raw.toString('utf8').trimStart() : '';
      let jsonBody = null;
      if (rawText.startsWith('{')) { try { jsonBody = JSON.parse(rawText); } catch { /* ignore */ } }
      const txt = (idx, key) => {
        if (jsonBody) return jsonBody[key] || '';
        return readTableStringField(raw, idx);
      };
      const owner = ownerFor(req);
      const sendErr = (status, code, message) => sendJson(res, status, { errors: [{ code, message }] });
      if (path.endsWith('/friend/friend-requests/all')) {
        const data = social ? social.listRequests(owner) : { incomingFriendRequests: [], outgoingFriendRequests: [] };
        if (log) log.info(`friends requests (${owner}): incoming=${data.incomingFriendRequests.length} outgoing=${data.outgoingFriendRequests.length}`);
        sendJson(res, 200, data);
        return true;
      }
      if (path.endsWith('/friend/friend-requests/send')) {
        const accountId = txt(1, 'ptcsAccountGuid');
        const screenName = txt(2, 'ptcsScreenName');
        const result = social ? social.sendRequest(owner, { accountId, screenName }) : { error: 'unavailable' };
        if (result.error === 'user_not_found') {
          sendErr(404, 40401, '找不到该训练家（请检查用户名/昵称）');
        } else if (result.error === 'self') {
          sendErr(400, 40001, '不能添加自己为好友');
        } else if (result.error === 'blocked') {
          sendErr(403, 40301, '无法向该用户发送好友请求');
        } else {
          if (log) log.info(`friend request send (${owner}) -> accountId=${accountId || '-'} name=${screenName || '-'} ok=${!!result.ok}`);
          sendJson(res, 200, { message: '' });
        }
        return true;
      }
      if (path.endsWith('/friend/friend-requests/accept')) {
        const targetId = txt(1, 'ptcsAccountGuid');
        const result = social ? social.acceptRequest(owner, targetId) : { error: 'unavailable' };
        if (result.error) {
          sendJson(res, 200, { message: 'friend request already handled' });
        } else {
          if (log) log.info(`friend request accept (${owner}) from ${targetId}`);
          sendJson(res, 200, { message: '' });
        }
        return true;
      }
      if (path.endsWith('/friend/friend-requests/reject')) {
        const targetId = txt(1, 'ptcsAccountGuid');
        if (social) social.rejectRequest(owner, targetId);
        sendJson(res, 200, { message: '' });
        return true;
      }
      if (path.endsWith('/friend/friend-requests/block')) {
        const targetId = txt(1, 'ptcsAccountGuid');
        if (social) social.block(owner, targetId);
        sendJson(res, 200, { message: '' });
        return true;
      }
      if (path.endsWith('/friend/friendships/remove')) {
        const targetId = txt(1, 'ptcsAccountGuid');
        if (social) social.removeFriend(owner, targetId);
        if (log) log.info(`friend removed (${owner}) -> ${targetId}`);
        sendJson(res, 200, {});
        return true;
      }
      if (path.endsWith('/friend/blocked/unblock')) {
        const targetId = txt(1, 'ptcsAccountGuid');
        if (social) social.unblock(owner, targetId);
        sendJson(res, 200, {});
        return true;
      }
      if (path.endsWith('/friend/blocked')) {
        sendJson(res, 200, { blockedInfos: social ? social.listBlocked(owner) : [] });
        return true;
      }
      if (log) log.warn(`unknown friend API: ${path}`);
      sendErr(404, 40400, 'Unknown friend API');
      return true;
    }

    if (path.includes('/commerce/v1/external/inventory/get') && req.method === 'POST') {
      await readBody(req, 64 * 1024).catch(() => Buffer.alloc(0));
      const inv = inventoryPayload();
      sendJsonExact(res, 200, jsonStringifyExact({
        items: inv.items,
        version: inv.version,
        currencies: currencyStacksFor(ownerFor(req))
      }));
      return true;
    }

    if (path.includes('/commerce/v1/external/progressions/get') && req.method === 'POST') {
      await readBody(req, 64 * 1024).catch(() => Buffer.alloc(0));
      sendJson(res, 200, { ProgressionResponses: [] });
      return true;
    }

    if (path.includes('/user/v1/external/profile/getAll') && req.method === 'POST') {
      const raw = await readBody(req, 64 * 1024).catch(() => Buffer.alloc(0));
      const rawText = raw.length ? raw.toString('utf8').trimStart() : '';
      let owner = '';
      if (rawText.startsWith('{')) {
        try { owner = JSON.parse(rawText).owner || ''; } catch { /* ignore */ }
      } else {
        owner = readTableStringField(raw, 0);
      }
      if (!owner) owner = ownerFor(req);
      ensureStarterContent(owner);
      const profile = players.getAllProfileEntries(owner).map((e) => (e.key === 'gifts' ? claimedGiftsProfile(e) : e));
      if (log) log.info(`profile getAll owner=${owner} keys=${profile.map((p) => p.key).join(',')}`);
      sendJson(res, 200, { owner, profile });
      return true;
    }

    if (path.includes('/user/v1/external/profile/get') && req.method === 'POST') {
      const raw = await readBody(req, 256 * 1024).catch(() => Buffer.alloc(0));
      const rawText = raw.length ? raw.toString('utf8').trimStart() : '';
      let owner = '';
      let keys = [];
      if (rawText.startsWith('{')) {
        try {
          const j = JSON.parse(rawText);
          owner = j.owner || '';
          keys = Array.isArray(j.keys) ? j.keys : [];
        } catch { /* ignore */ }
      } else {
        owner = readTableStringField(raw, 0);
        keys = readTableStringVector(raw, 1);
      }
      if (!owner) owner = ownerFor(req);
      ensureStarterContent(owner);
      if (!keys.length) keys = ['player'];
      const profile = keys.map((k) => (k === 'gifts' ? claimedGiftsProfile(players.getProfile(owner, k)) : players.getProfile(owner, k)));
      if (log) log.info(`profile get owner=${owner} keys=${keys.join(',')}`);
      sendJson(res, 200, { owner, profile });
      return true;
    }

    if (path.includes('/user/v1/external/data/get') && req.method === 'POST') {
      const raw = await readBody(req, 256 * 1024).catch(() => Buffer.alloc(0));
      const fields = raw.length ? readTableStrings(raw) : [];
      const key = fields[0] || '';
      const dataOwner = ownerFor(req);
      ensureStarterContent(dataOwner);
      const entry = players.getUserData(dataOwner, key);
      sendJson(res, 200, { key, data: entry.data.toString('base64'), version: entry.version });
      return true;
    }

    if ((path.includes('/user/v1/external/data/overwrite') || path.includes('/user/v1/external/data/save')) && req.method === 'POST') {
      const raw = await readBody(req, 512 * 1024).catch(() => Buffer.alloc(0));
      const fields = raw.length ? readTableStrings(raw) : [];
      const key = fields[0] || '';
      const dataStr = fields[1] !== undefined && fields[1] !== null ? fields[1] : '';
      const version = players.setUserData(ownerFor(req), key, Buffer.from(dataStr, 'utf8'));
      if (log) log.info('user data ' + path.slice(path.indexOf('/user/')) + ' key=' + key + ' bytes=' + Buffer.byteLength(dataStr));
      sendJson(res, 200, { key, newVersion: version });
      return true;
    }

    if (path.includes('/commerce/v1/external/wallet/get') && req.method === 'POST') {
      await readBody(req, 64 * 1024).catch(() => Buffer.alloc(0));
      sendJson(res, 200, { currencyStacks: currencyStacksFor(ownerFor(req)), version: 1 });
      return true;
    }

    if (path.includes('/commerce/v1/external/shop/offerings/active') && req.method === 'POST') {
      await readBody(req, 64 * 1024).catch(() => Buffer.alloc(0));
      sendJson(res, 200, { shopOfferingInfos: [] });
      return true;
    }

    if (path.includes('/gameserver/v1/external/query') && req.method === 'POST') {
      const raw = await readBody(req, 512 * 1024).catch(() => Buffer.alloc(0));
      const { queryId, context: queryContext } = parseQueryRequest(raw);
      const queryOwner = ownerFor(req);
      let result = {};
      if (queryId === 'get-active-match-id') result = { matchID: '' };
      else if (queryId === 'set-preferred-locale') {
        const locale = queryContext && typeof queryContext.localeToSet === 'string' && queryContext.localeToSet
          ? queryContext.localeToSet
          : 'en';
        players.updatePlayerProfileData(queryOwner, { preferredLocale: locale });
        result = Object.assign({ success: true, locale }, profileResponseFields(queryOwner));
      } else if (queryId === 'player-setup-get-ftue-version') result = { ftueVersion: 'r41', ftueCheckpoint: 16 };
      else if (queryId === 'reset-ftue') result = { didPerformReset: false };
      else if (queryId === 'prestige-setup-get-info' || queryId === 'prestige-calculate-experience-and-rewards' || queryId === 'prestige-finalize-prestige-update') {
        result = prestigeQueryResult(queryOwner);
      } else if (queryId === 'season-rank-get-season-rank-info' || queryId === 'season-rank-clear-previous-match-exp-delta') {
        const prizeIds = currentSeasonPrizeIds();
        const ranked = players.getRankedStats(queryOwner);
        result = {
          error: 0,
          message: null,
          exp: ranked.exp,
          highestExp: ranked.highestExp,
          wins: ranked.wins,
          losses: ranked.losses,
          seasonMatches: ranked.seasonMatches,
          consecutiveWins: ranked.consecutiveWins,
          previousMatchExpDelta: queryId === 'season-rank-clear-previous-match-exp-delta' ? 0 : ranked.previousMatchExpDelta,
          competitiveElo: ranked.competitiveElo,
          competitiveEloDefault: ranked.competitiveEloDefault,
          claimedPrizeValues_V_1_0: prizeIds,
          currentSeason: ranked.season
        };
      } else if (queryId === 'season-rank-setup-claim-rewards-v-1-0') {
        result = {
          error: 0,
          message: null,
          grantedItems: {},
          grantedCurrencies: {},
          grantedDecks: [],
          grantedItemSets: [],
          prizes: {},
          prizes_V_1_0: [],
          claimedPrizes_V_1_0: currentSeasonPrizeIds()
        };
      } else if (queryId === 'season-rewards-get-v-1-0') {
        const ranked = players.getRankedStats(queryOwner);
        result = {
          error: 0,
          message: null,
          currentSeason: ranked.season,
          newSeasonExp: ranked.exp,
          seasonMatches: ranked.seasonMatches,
          competitiveElo: ranked.competitiveElo,
          grantedItems: []
        };
      } else if (queryId === 'read-all-player-stats') {
        result = { error: 0, message: null, gameTypeAndModeStats: {} };
      } else if (queryId === 'quest-setup-get-active-quests') {
        result = { error: 0, message: null };
      } else if (queryId === 'get-card-dex-status' || queryId === 'get-lesson-progress') {
        result = { error: 0, message: null };
      } else if (queryId === 'inventory-setup-repair-item-guids') {
        result = { error: 0, message: null, remappedItems: {}, failedItems: {} };
      } else if (queryId === 'inventory-setup-convert-softcurrency') {
        result = 0;
      } else if (queryId === 'gift-setup-claim-v-1-0') {
        result = {
          error: 0,
          message: null,
          gifts_V_1_0: [],
          claimedGifts_V_1_0: allGiftIds(),
          grantedItems: {},
          grantedCurrencies: {},
          grantedDecks: [],
          grantedItemSets: []
        };
      } else if (queryId === 'offline-get-ai-customizations') {
        result = { error: 0, message: null, customization: getAiCustomization() };
      } else if (queryId === 'game-get-gamedata') {
        result = { error: 0, message: null, gameData: gameDataBase() };
      } else if (queryId === 'card-get-carddata') {
        // Quaxly.PartyBar behavior: serve real CardSource definitions from
        // <rainierDataDir>/card-carddefinitions/<set>/<cardID>.json when available.
        // Without that data, return an empty list (the LAN Bridge can synthesize a
        // simplified fallback in the client).
        result = cardDefinitionsAvailable()
          ? readCardDataResponse(raw)
          : { error: 0, message: null, cardData: '[]' };
        if (log && cardDefinitionsAvailable()) {
          const got = result && typeof result.cardData === 'string' && result.cardData !== '[]' ? result.cardData.split('"cardSourceID"').length - 1 : 0;
          log.info('card-get-carddata real definitions -> ' + got + (result && result.error ? ' error=' + result.error : ''));
        }
      } else if (queryId === 'player-setup-set-active-deck' || queryId === 'player-unset-active-deck') {
        const ctx = queryContext || {};
        const deckId = queryId === 'player-setup-set-active-deck'
          ? String(ctx.deckToSetActive || '')
          : '';
        result = setActiveDeck(queryOwner, ctx.gameModeForDeck, deckId);
      } else if (queryId === 'get-expansion-challenge-profile' || queryId === 'set-expansion-challenge-welcome-seen' || queryId === 'award-xp-from-match' || queryId === 'grant-previous-pending-rewards') {
        result = {
          error: 0,
          message: null,
          profileData: expansionProfileData(queryOwner),
          grantedData: {}
        };
      } else if (queryId === 'get-updated-expansion-challenge-archive-and-profile') {
        result = {
          error: 0,
          message: null,
          activeConfig: ACTIVE_EXPANSION_CHALLENGE_ID,
          archivedConfigs: [],
          profileData: expansionProfileData(queryOwner)
        };
      }
      if (log) log.info(`gameserver query ${queryId} -> ${JSON.stringify(result).slice(0, 200)}`);
      const resultBytes = Buffer.from(JSON.stringify(result), 'utf8');
      sendJson(res, 200, { result: resultBytes.toString('base64'), collections: [] });
      return true;
    }

    if (sdkAuth && path.includes('/account/v1/external/token/')) {
      if (await sdkAuth(req, res, url)) return true;
    }

    if (path.includes('/gameserver/v1/external/service/info') && req.method === 'POST') {
      await readBody(req, 64 * 1024).catch(() => Buffer.alloc(0));
      if (log) log.info('service/info requested');
      sendJson(res, 200, {
        image: 'gameserver:lan',
        commit: 'lan',
        sdkVersion: config.sdkVersion || '63.0.0.0',
        engineSource: 'MatchLogic',
        engineVersion: config.engineVersion || '82.0.0.0',
        timeTravelOffset: 0,
        engineAssemblyVersion: config.engineVersion || '82.0.0.0',
        dependencyVersions: {}
      });
      return true;
    }

    if (path.startsWith('/api/')) {
      const raw = await readBody(req, 512 * 1024).catch(() => Buffer.alloc(0));
      if (capture) capture.recordHttp(req.method, path + url.search, req.headers, raw);
      if (log) log.warn(`unimplemented API: ${req.method} ${path}`);
      sendJson(res, 404, { code: 'NOT_IMPLEMENTED', message: 'LAN server Phase 1 does not implement ' + req.method + ' ' + path });
      return true;
    }

    return false;
  };
}

module.exports = { createServicesHandler };

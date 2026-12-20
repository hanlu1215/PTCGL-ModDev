'use strict';

const crypto = require('crypto');
const fs = require('fs');
const path = require('path');

function randomToken(bytes = 24) {
  return crypto.randomBytes(bytes).toString('base64url');
}

function hashPassword(password, salt) {
  return crypto.scryptSync(String(password), salt, 32).toString('hex');
}

function normalizeUsername(value) {
  return String(value || '').trim().toLowerCase();
}

/**
 * Account/session store for the LAN server.
 * Contract follows Quaxly.PartyConnector.AccountClient:
 *   login start -> browser approval -> poll -> refreshToken -> accessToken -> profile / revoke.
 *
 * When options.dataDir is provided, users, refresh tokens and access tokens are persisted to
 * <dataDir>/accounts.json so accounts and sessions survive NAS restarts.
 */
class Store {
  constructor(options = {}) {
    this.now = options.now || (() => Date.now());
    this.loginTtlMs = options.loginTtlMs || 5 * 60 * 1000;
    this.accessTtlMs = options.accessTtlMs || 60 * 60 * 1000;
    this.refreshTtlMs = options.refreshTtlMs || 30 * 24 * 60 * 60 * 1000;
    this.pending = new Map();       // requestId -> login request (ephemeral)
    this.refreshTokens = new Map(); // refreshToken -> { userId, expiresAt, revoked }
    this.accessTokens = new Map();  // accessToken -> { userId, refreshToken, expiresAt }
    this.users = new Map();         // userId -> { id, name, username, passwordSalt, passwordHash, createdAt }
    this.dataDir = options.dataDir || '';
    this.dataFile = this.dataDir ? path.join(this.dataDir, 'accounts.json') : '';
    this.log = options.log || null;
    this.load();
  }

  load() {
    if (!this.dataFile || !fs.existsSync(this.dataFile)) return;
    try {
      const data = JSON.parse(fs.readFileSync(this.dataFile, 'utf8'));
      for (const u of (data.users || [])) {
        if (u && u.id) this.users.set(u.id, u);
      }
      for (const [token, rec] of Object.entries(data.refreshTokens || {})) {
        if (rec && rec.userId) this.refreshTokens.set(token, rec);
      }
      for (const [token, rec] of Object.entries(data.accessTokens || {})) {
        if (rec && rec.userId && rec.expiresAt > this.now()) this.accessTokens.set(token, rec);
      }
      if (this.log) this.log.info(`store loaded: users=${this.users.size} refreshTokens=${this.refreshTokens.size}`);
    } catch (err) {
      if (this.log) this.log.warn(`store load failed: ${err.message}`);
    }
  }

  save() {
    if (!this.dataFile) return;
    try {
      fs.mkdirSync(this.dataDir, { recursive: true });
      const data = {
        version: 1,
        users: [...this.users.values()],
        refreshTokens: Object.fromEntries(this.refreshTokens),
        accessTokens: Object.fromEntries(this.accessTokens)
      };
      const tmp = this.dataFile + '.tmp';
      fs.writeFileSync(tmp, JSON.stringify(data, null, 2), 'utf8');
      fs.renameSync(tmp, this.dataFile);
    } catch (err) {
      if (this.log) this.log.warn(`store save failed: ${err.message}`);
    }
  }

  issueLogin() {
    const now = this.now();
    const requestId = randomToken(12);
    const pollSecret = randomToken(24);
    const login = {
      requestId,
      pollSecret,
      createdAt: now,
      expiresAt: now + this.loginTtlMs,
      approved: false,
      claimed: false,
      refreshToken: null,
      userId: null
    };
    this.pending.set(requestId, login);
    return login;
  }

  getPending(requestId) {
    const login = this.pending.get(requestId);
    if (!login) return null;
    if (login.expiresAt <= this.now()) {
      this.pending.delete(requestId);
      return null;
    }
    return login;
  }

  findUserByUsername(username) {
    const key = normalizeUsername(username);
    if (!key) return null;
    for (const u of this.users.values()) {
      if (normalizeUsername(u.username || u.name) === key) return u;
    }
    return null;
  }

  findOrCreateNamedUser(displayName) {
    const name = String(displayName || '').trim().slice(0, 32) || 'LAN Trainer';
    for (const u of this.users.values()) {
      if (u.name === name) return u;
    }
    const user = {
      id: crypto.randomUUID(),
      name,
      username: normalizeUsername(name),
      passwordSalt: null,
      passwordHash: null,
      createdAt: this.now()
    };
    this.users.set(user.id, user);
    return user;
  }

  createUser(username, password, displayName) {
    const uname = normalizeUsername(username);
    if (uname.length < 2 || uname.length > 32) return { error: 'invalid_username' };
    if (String(password || '').length < 3) return { error: 'weak_password' };
    if (this.findUserByUsername(uname)) return { error: 'username_taken' };
    const salt = crypto.randomBytes(16).toString('hex');
    const user = {
      id: crypto.randomUUID(),
      username: uname,
      name: String(displayName || username || '').trim().slice(0, 32) || uname,
      passwordSalt: salt,
      passwordHash: hashPassword(password, salt),
      createdAt: this.now()
    };
    this.users.set(user.id, user);
    this.save();
    return { ok: true, user };
  }

  listUsers() {
    return [...this.users.values()].map((u) => ({
      id: u.id,
      username: u.username || normalizeUsername(u.name),
      name: u.name,
      hasPassword: !!u.passwordHash,
      createdAt: u.createdAt
    }));
  }

  updateUser(userId, { username, displayName }) {
    const user = this.users.get(userId);
    if (!user) return { error: 'not_found' };
    let nextUsername = normalizeUsername(username);
    if (nextUsername.length < 2 || nextUsername.length > 32) return { error: 'invalid_username' };
    const existing = this.findUserByUsername(nextUsername);
    if (existing && existing.id !== userId) return { error: 'username_taken' };
    const nextName = String(displayName || '').trim().slice(0, 32) || user.name || nextUsername;
    user.username = nextUsername;
    user.name = nextName;
    this.save();
    return { ok: true, user };
  }

  setPassword(userId, password) {
    const user = this.users.get(userId);
    if (!user) return { error: 'not_found' };
    if (String(password || '').length < 3) return { error: 'weak_password' };
    const salt = crypto.randomBytes(16).toString('hex');
    user.passwordSalt = salt;
    user.passwordHash = hashPassword(password, salt);
    this.save();
    return { ok: true, user };
  }

  findUserById(userId) {
    return this.users.get(userId) || null;
  }

  authenticate(username, password) {
    const user = this.findUserByUsername(username);
    if (!user || !user.passwordHash || !user.passwordSalt) return { error: 'bad_credentials' };
    const candidate = Buffer.from(hashPassword(password, user.passwordSalt), 'hex');
    const expected = Buffer.from(user.passwordHash, 'hex');
    if (candidate.length !== expected.length || !crypto.timingSafeEqual(candidate, expected)) {
      return { error: 'bad_credentials' };
    }
    return { ok: true, user };
  }

  completeApprove(login, user) {
    const refreshToken = randomToken(32);
    this.refreshTokens.set(refreshToken, { userId: user.id, expiresAt: this.now() + this.refreshTtlMs, revoked: false });
    login.approved = true;
    login.refreshToken = refreshToken;
    login.userId = user.id;
    this.save();
    return { ok: true, login, user };
  }

  /**
   * Approve a pending login.
   * - string: legacy nickname login (auto-creates account without password)
   * - object { mode: 'register', username, password, displayName }
   * - object { mode: 'login', username, password }
   * - object { name }: legacy nickname login
   */
  approveLogin(requestId, input) {
    const login = this.getPending(requestId);
    if (!login) return { error: 'expired' };
    if (login.approved) return { error: 'already_approved', login };

    if (typeof input === 'string') {
      return this.completeApprove(login, this.findOrCreateNamedUser(input));
    }
    const opts = input || {};
    const mode = opts.mode || (opts.password !== undefined && opts.username ? 'login' : 'name');
    if (mode === 'register') {
      const created = this.createUser(opts.username, opts.password, opts.displayName || opts.username);
      if (created.error) return { error: created.error };
      return this.completeApprove(login, created.user);
    }
    if (mode === 'login') {
      const auth = this.authenticate(opts.username, opts.password);
      if (auth.error) return { error: auth.error };
      return this.completeApprove(login, auth.user);
    }
    return this.completeApprove(login, this.findOrCreateNamedUser(opts.name || opts.displayName || opts.username));
  }

  pollLogin(requestId, pollSecret) {
    const login = this.pending.get(requestId);
    if (!login || login.pollSecret !== pollSecret || login.expiresAt <= this.now()) {
      this.pending.delete(requestId);
      return { status: 'expired' };
    }
    if (login.claimed) return { status: 'expired' };
    if (!login.approved) return { status: 'pending' };
    login.claimed = true;
    this.pending.delete(requestId);
    return { status: 'ok', refreshToken: login.refreshToken };
  }

  exchangeRefresh(refreshToken) {
    const rec = this.refreshTokens.get(refreshToken);
    if (!rec || rec.revoked || rec.expiresAt <= this.now()) return null;
    const accessToken = randomToken(32);
    const expiresAt = this.now() + this.accessTtlMs - 1000;
    this.accessTokens.set(accessToken, { userId: rec.userId, refreshToken, expiresAt });
    this.save();
    return { accessToken, expiresAt };
  }

  profileForAccess(accessToken) {
    const rec = this.accessTokens.get(accessToken);
    if (!rec || rec.expiresAt <= this.now()) {
      if (rec) this.accessTokens.delete(accessToken);
      return null;
    }
    const user = this.users.get(rec.userId);
    return user ? { id: user.id, name: user.name } : null;
  }

  sessionForAccess(accessToken) {
    const rec = this.accessTokens.get(accessToken);
    if (!rec || rec.expiresAt <= this.now()) {
      if (rec) this.accessTokens.delete(accessToken);
      return null;
    }
    const user = this.users.get(rec.userId);
    if (!user) return null;
    return {
      userId: user.id,
      refreshToken: rec.refreshToken,
      sessionId: crypto.createHash('sha256').update('refresh:' + rec.refreshToken).digest('hex'),
      expiresAt: rec.expiresAt
    };
  }

  revokeRefresh(refreshToken) {
    const rec = this.refreshTokens.get(refreshToken);
    if (!rec) return false;
    rec.revoked = true;
    for (const [token, a] of this.accessTokens) {
      if (a.refreshToken === refreshToken) this.accessTokens.delete(token);
    }
    this.save();
    return true;
  }

  stats() {
    return {
      users: this.users.size,
      pendingLogins: this.pending.size,
      activeRefreshTokens: [...this.refreshTokens.values()].filter((r) => !r.revoked && r.expiresAt > this.now()).length
    };
  }
}

module.exports = { Store, randomToken };

'use strict';

const crypto = require('crypto');

function randomToken(bytes = 24) {
  return crypto.randomBytes(bytes).toString('base64url');
}

/**
 * In-memory account/session store for the LAN server.
 * Contract follows Quaxly.PartyConnector.AccountClient:
 *   login start -> browser approval -> poll -> refreshToken -> accessToken -> profile / revoke.
 */
class Store {
  constructor(options = {}) {
    this.now = options.now || (() => Date.now());
    this.loginTtlMs = options.loginTtlMs || 5 * 60 * 1000;
    this.accessTtlMs = options.accessTtlMs || 60 * 60 * 1000;
    this.refreshTtlMs = options.refreshTtlMs || 30 * 24 * 60 * 60 * 1000;
    this.pending = new Map();      // requestId -> login request
    this.refreshTokens = new Map(); // refreshToken -> { userId, expiresAt, revoked }
    this.accessTokens = new Map();  // accessToken -> { userId, refreshToken, expiresAt }
    this.users = new Map();         // userId -> { id, name, createdAt }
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

  approveLogin(requestId, displayName) {
    const login = this.getPending(requestId);
    if (!login) return { error: 'expired' };
    if (login.approved) return { error: 'already_approved', login };
    const name = String(displayName || '').trim().slice(0, 32) || 'LAN Trainer';
    let user = null;
    for (const u of this.users.values()) {
      if (u.name === name) { user = u; break; }
    }
    if (!user) {
      user = { id: 'u_' + randomToken(8), name, createdAt: this.now() };
      this.users.set(user.id, user);
    }
    const refreshToken = randomToken(32);
    this.refreshTokens.set(refreshToken, { userId: user.id, expiresAt: this.now() + this.refreshTtlMs, revoked: false });
    login.approved = true;
    login.refreshToken = refreshToken;
    login.userId = user.id;
    return { ok: true, login, user };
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

  revokeRefresh(refreshToken) {
    const rec = this.refreshTokens.get(refreshToken);
    if (!rec) return false;
    rec.revoked = true;
    for (const [token, a] of this.accessTokens) {
      if (a.refreshToken === refreshToken) this.accessTokens.delete(token);
    }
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

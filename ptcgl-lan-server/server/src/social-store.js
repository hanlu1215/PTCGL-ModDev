'use strict';

const fs = require('fs');
const path = require('path');
const crypto = require('crypto');

/**
 * Persistent friend relationships, friend requests and block list, keyed by account GUID.
 * Stored in <dataDir>/social.json so friends survive server restarts.
 */
class SocialStore {
  constructor(options = {}) {
    this.dataDir = options.dataDir || '';
    this.file = this.dataDir ? path.join(this.dataDir, 'social.json') : '';
    this.store = options.store || null;
    this.log = options.log || null;
    this.data = { version: 1, friendships: [], requests: [], blocks: [] };
    this.load();
  }

  load() {
    if (!this.file || !fs.existsSync(this.file)) return;
    try {
      const raw = JSON.parse(fs.readFileSync(this.file, 'utf8'));
      if (raw && typeof raw === 'object') {
        this.data = {
          version: 1,
          friendships: Array.isArray(raw.friendships) ? raw.friendships : [],
          requests: Array.isArray(raw.requests) ? raw.requests : [],
          blocks: Array.isArray(raw.blocks) ? raw.blocks : []
        };
      }
    } catch (err) {
      if (this.log) this.log.warn(`social load failed: ${err.message}`);
    }
  }

  save() {
    if (!this.file) return;
    try {
      fs.mkdirSync(this.dataDir, { recursive: true });
      const tmp = this.file + '.tmp';
      fs.writeFileSync(tmp, JSON.stringify(this.data, null, 2), 'utf8');
      fs.renameSync(tmp, this.file);
    } catch (err) {
      if (this.log) this.log.warn(`social save failed: ${err.message}`);
    }
  }

  userInfo(id) {
    if (!this.store || !id) return null;
    const user = this.store.findUserById(id);
    if (!user) return null;
    return { id: user.id, username: user.username || user.name, name: user.name };
  }

  findUser({ accountId, screenName }) {
    if (this.store) {
      if (accountId) {
        const byId = this.store.findUserById(accountId);
        if (byId) return byId;
      }
      if (screenName) {
        const wanted = String(screenName).trim();
        for (const u of this.store.users.values()) {
          if ((u.username || '').toLowerCase() === wanted.toLowerCase() || (u.name || '').toLowerCase() === wanted.toLowerCase()) return u;
        }
      }
    }
    return null;
  }

  areFriends(a, b) {
    return this.data.friendships.some((f) => (f.userA === a && f.userB === b) || (f.userA === b && f.userB === a));
  }

  isBlocked(owner, target) {
    return this.data.blocks.some((b) => b.owner === owner && b.target === target);
  }

  listFriends(userId) {
    const out = [];
    for (const f of this.data.friendships) {
      const otherId = f.userA === userId ? f.userB : (f.userB === userId ? f.userA : null);
      if (!otherId) continue;
      const info = this.userInfo(otherId);
      out.push({
        friendshipId: f.id,
        friendAccountId: otherId,
        friendScreenName: info ? info.name : otherId,
        online: true
      });
    }
    return out;
  }

  listRequests(userId) {
    const incoming = [];
    const outgoing = [];
    for (const r of this.data.requests) {
      if (r.to === userId) {
        const info = this.userInfo(r.from);
        incoming.push({
          friendRequestId: r.id,
          friendAccountId: r.from,
          friendScreenName: info ? info.name : r.from,
          friendProfileData: [],
          online: false
        });
      } else if (r.from === userId) {
        const info = this.userInfo(r.to);
        outgoing.push({
          friendRequestId: r.id,
          friendAccountId: r.to,
          friendScreenName: info ? info.name : r.to,
          friendProfileData: [],
          online: false
        });
      }
    }
    return { incomingFriendRequests: incoming, outgoingFriendRequests: outgoing };
  }

  sendRequest(fromId, { accountId, screenName }) {
    const target = this.findUser({ accountId, screenName });
    if (!target) return { error: 'user_not_found' };
    if (target.id === fromId) return { error: 'self' };
    if (this.isBlocked(target.id, fromId) || this.isBlocked(fromId, target.id)) return { error: 'blocked' };
    if (this.areFriends(fromId, target.id)) return { ok: true, alreadyFriends: true, request: null };
    let req = this.data.requests.find((r) =>
      (r.from === fromId && r.to === target.id) || (r.from === target.id && r.to === fromId));
    if (!req) {
      req = { id: crypto.randomUUID(), from: fromId, to: target.id, createdAt: Date.now() };
      this.data.requests.push(req);
      this.save();
      if (this.log) this.log.info(`friend request ${req.id}: ${fromId} -> ${target.id} (${target.name})`);
    }
    return { ok: true, request: req, target };
  }

  acceptRequest(userId, targetId) {
    const idx = this.data.requests.findIndex((r) => r.to === userId && r.from === targetId);
    if (idx < 0) return { error: 'not_found' };
    this.data.requests.splice(idx, 1);
    if (!this.areFriends(userId, targetId)) {
      this.data.friendships.push({ id: crypto.randomUUID(), userA: userId, userB: targetId, createdAt: Date.now() });
    }
    this.save();
    if (this.log) this.log.info(`friend accepted: ${userId} <-> ${targetId}`);
    return { ok: true };
  }

  rejectRequest(userId, targetId) {
    const before = this.data.requests.length;
    this.data.requests = this.data.requests.filter((r) => !((r.to === userId && r.from === targetId) || (r.from === userId && r.to === targetId)));
    if (this.data.requests.length !== before) this.save();
    return { ok: true };
  }

  removeFriend(userId, targetId) {
    const before = this.data.friendships.length;
    this.data.friendships = this.data.friendships.filter((f) => !((f.userA === userId && f.userB === targetId) || (f.userA === targetId && f.userB === userId)));
    if (this.data.friendships.length !== before) this.save();
    return { ok: true };
  }

  block(userId, targetId) {
    this.rejectRequest(userId, targetId);
    this.removeFriend(userId, targetId);
    if (!this.isBlocked(userId, targetId)) {
      this.data.blocks.push({ owner: userId, target: targetId, createdAt: Date.now() });
      this.save();
    }
    return { ok: true };
  }

  unblock(userId, targetId) {
    this.data.blocks = this.data.blocks.filter((b) => !(b.owner === userId && b.target === targetId));
    this.save();
    return { ok: true };
  }

  listBlocked(userId) {
    const out = [];
    for (const b of this.data.blocks) {
      if (b.owner !== userId) continue;
      const info = this.userInfo(b.target);
      out.push({ blockedAccountId: b.target, blockedScreenName: info ? info.name : b.target });
    }
    return out;
  }
}

module.exports = { SocialStore };

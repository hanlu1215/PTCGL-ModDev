'use strict';

const { readBody, readJson, sendJson, sendText, sendEmpty, getBearer, escapeHtml } = require('./http-util');

function loginPage({ requestId, platform, error }) {
  return `<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>PTCGL LAN Server · 登录</title>
<style>
body{font-family:system-ui,"Microsoft YaHei",sans-serif;background:#f2f4f8;margin:0;padding:32px;color:#1f2937}
.card{max-width:440px;margin:0 auto;background:#fff;border-radius:14px;padding:28px;box-shadow:0 8px 28px rgba(0,0,0,.08)}
h1{font-size:20px;margin:0 0 8px}p{color:#4b5563;line-height:1.6}
input[type=text]{width:100%;box-sizing:border-box;padding:10px 12px;border:1px solid #cbd5e1;border-radius:8px;font-size:15px;margin:10px 0 16px}
button{background:#2563eb;color:#fff;border:0;border-radius:8px;padding:10px 18px;font-size:15px;cursor:pointer}
button:hover{background:#1d4ed8}.err{color:#b91c1c;margin-bottom:12px}.meta{font-size:12px;color:#6b7280;word-break:break-all}
</style></head><body><div class="card">
<h1>PTCGL 局域网服务器 · 账号登录</h1>
<p>游戏客户端正在请求登录局域网服务器。输入你的训练家昵称并确认即可完成登录（账号仅保存在本服务器内存中）。</p>
${error ? `<div class="err">${escapeHtml(error)}</div>` : ''}
<form method="post" action="/login">
<input type="hidden" name="requestId" value="${escapeHtml(requestId)}">
<label for="name">训练家昵称</label>
<input id="name" type="text" name="name" maxlength="32" placeholder="例如：小智" value="LAN Trainer" autofocus>
<button type="submit">确认登录</button>
</form>
<p class="meta">requestId: ${escapeHtml(requestId)}${platform ? ' · platform: ' + escapeHtml(platform) : ''}</p>
</div></body></html>`;
}

function approvedPage(user) {
  return `<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><title>登录完成</title></head>
<body style="font-family:system-ui,'Microsoft YaHei',sans-serif;padding:40px;text-align:center">
<h2>登录已确认</h2><p>训练家：${escapeHtml(user.name)}</p><p>可以关闭此页面，返回游戏客户端。</p></body></html>`;
}

function createAccountHandler(store, config, log) {
  return async function handleAccount(req, res, url) {
    const path = url.pathname;

    if (path === '/api/game/login' && req.method === 'POST') {
      const login = store.issueLogin();
      sendJson(res, 200, {
        requestId: login.requestId,
        pollSecret: login.pollSecret,
        loginUrl: '/login?requestId=' + encodeURIComponent(login.requestId),
        expiresAt: new Date(login.expiresAt).toISOString(),
        intervalSeconds: 1
      });
      return true;
    }

    if (path === '/api/game/login/poll' && req.method === 'POST') {
      const body = await readJson(req);
      if (!body || typeof body.requestId !== 'string' || typeof body.pollSecret !== 'string') {
        sendJson(res, 400, { code: 'BAD_REQUEST', message: 'requestId and pollSecret are required' });
        return true;
      }
      const result = store.pollLogin(body.requestId, body.pollSecret);
      if (result.status === 'pending') {
        sendJson(res, 202, { status: 'pending' });
      } else if (result.status === 'ok') {
        sendJson(res, 200, { refreshToken: result.refreshToken });
      } else {
        sendJson(res, 410, { code: 'EXPIRED', message: 'Login request expired or was already claimed' });
      }
      return true;
    }

    if (path === '/login' && req.method === 'GET') {
      const requestId = url.searchParams.get('requestId') || '';
      const platform = url.searchParams.get('platform') || '';
      if (!store.getPending(requestId)) {
        sendText(res, 410, '登录请求不存在或已过期，请回到游戏重新发起登录。');
        return true;
      }
      sendText(res, 200, loginPage({ requestId, platform }), 'text/html; charset=utf-8');
      return true;
    }

    if (path === '/login' && req.method === 'POST') {
      const raw = (await readBody(req, 16 * 1024)).toString('utf8');
      const params = new URLSearchParams(raw);
      const requestId = params.get('requestId') || '';
      const name = params.get('name') || '';
      const result = store.approveLogin(requestId, name);
      if (result.error === 'expired') {
        sendText(res, 410, '登录请求已过期，请回到游戏重试。');
      } else if (result.error) {
        sendText(res, 409, '该登录请求已经确认过。');
      } else {
        if (log) log.info(`approve login request ${requestId} as "${result.user.name}" (${result.user.id})`);
        sendText(res, 200, approvedPage(result.user), 'text/html; charset=utf-8');
      }
      return true;
    }

    if (path === '/api/user/token' && req.method === 'POST') {
      const refresh = getBearer(req);
      if (!refresh) {
        sendJson(res, 401, { code: 'UNAUTHENTICATED', message: 'Missing refresh token' });
        return true;
      }
      const access = store.exchangeRefresh(refresh);
      if (!access) {
        sendJson(res, 401, { code: 'UNAUTHENTICATED', message: 'Invalid or expired refresh token' });
        return true;
      }
      sendJson(res, 200, {
        accessToken: access.accessToken,
        expiresAt: new Date(access.expiresAt).toISOString()
      });
      return true;
    }

    if (path === '/api/user/profile' && req.method === 'GET') {
      const access = getBearer(req);
      const profile = access ? store.profileForAccess(access) : null;
      if (!profile) {
        sendJson(res, 401, { code: 'UNAUTHENTICATED', message: 'Invalid or expired access token' });
        return true;
      }
      sendJson(res, 200, { id: profile.id, name: profile.name });
      return true;
    }

    if (path === '/api/user/session' && req.method === 'DELETE') {
      const refresh = getBearer(req);
      if (refresh && store.revokeRefresh(refresh)) {
        sendEmpty(res, 204);
      } else {
        sendJson(res, 401, { code: 'UNAUTHENTICATED', message: 'Unknown refresh token' });
      }
      return true;
    }

    return false;
  };
}

module.exports = { createAccountHandler };

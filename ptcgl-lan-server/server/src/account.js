'use strict';

const { readBody, readJson, sendJson, sendText, sendEmpty, getBearer, escapeHtml } = require('./http-util');

function loginPage({ requestId, platform, error, mode }) {
  const isRegister = mode === 'register';
  return `<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>PTCGL LAN Server · 登录</title>
<style>
body{font-family:system-ui,"Microsoft YaHei",sans-serif;background:#f2f4f8;margin:0;padding:32px;color:#1f2937}
.card{max-width:440px;margin:0 auto;background:#fff;border-radius:14px;padding:28px;box-shadow:0 8px 28px rgba(0,0,0,.08)}
h1{font-size:20px;margin:0 0 8px}p{color:#4b5563;line-height:1.6}
label{display:block;font-size:13px;color:#374151;margin-top:10px}
input[type=text],input[type=password]{width:100%;box-sizing:border-box;padding:10px 12px;border:1px solid #cbd5e1;border-radius:8px;font-size:15px;margin:6px 0 10px}
button{background:#2563eb;color:#fff;border:0;border-radius:8px;padding:10px 18px;font-size:15px;cursor:pointer;margin-top:6px}
button:hover{background:#1d4ed8}button.secondary{background:#64748b}button.secondary:hover{background:#475569}
.row{display:flex;gap:10px;flex-wrap:wrap}.err{color:#b91c1c;margin-bottom:12px}.hint{font-size:12px;color:#6b7280;line-height:1.5}.meta{font-size:12px;color:#6b7280;word-break:break-all;margin-top:16px}
hr{border:0;border-top:1px solid #e5e7eb;margin:20px 0}
</style></head><body><div class="card">
<h1>PTCGL 局域网服务器 · 账号</h1>
<p>游戏客户端正在请求登录局域网服务器。首次使用请先注册账号；之后用同一账号登录即可继续使用已保存的数据。账号数据保存在服务器上。</p>
${error ? `<div class="err">${escapeHtml(error)}</div>` : ''}
<form method="post" action="/login">
<input type="hidden" name="requestId" value="${escapeHtml(requestId)}">
<input type="hidden" name="mode" value="login">
<label for="login-user">用户名</label>
<input id="login-user" type="text" name="username" maxlength="32" placeholder="输入用户名" autocomplete="username" autofocus>
<label for="login-pass">密码</label>
<input id="login-pass" type="password" name="password" maxlength="64" placeholder="输入密码" autocomplete="current-password">
<button type="submit">登录</button>
</form>
<hr>
<form method="post" action="/login">
<input type="hidden" name="requestId" value="${escapeHtml(requestId)}">
<input type="hidden" name="mode" value="register">
<label for="reg-user">注册新账号 · 用户名</label>
<input id="reg-user" type="text" name="username" maxlength="32" placeholder="2-32 个字符" autocomplete="username">
<label for="reg-name">训练家昵称（可选）</label>
<input id="reg-name" type="text" name="displayName" maxlength="32" placeholder="留空则使用用户名">
<label for="reg-pass">密码</label>
<input id="reg-pass" type="password" name="password" maxlength="64" placeholder="至少 3 个字符" autocomplete="new-password">
<button type="submit" class="secondary">注册并登录</button>
</form>
<p class="hint">新注册账号按新账号数据开始（1 级、0 经验、真实排位初始分），并赠送初始热门卡组与默认装扮；超级账号 hanlu1215 保持满级满资源。每次登出后都会回到此页面，可输入其他账号登录或注册新账号。</p>
<p><a href="/accounts${requestId ? '?requestId=' + encodeURIComponent(requestId) : ''}">账号管理 / 修改用户名与密码</a></p>
<p class="meta">requestId: ${escapeHtml(requestId)}${platform ? ' · platform: ' + escapeHtml(platform) : ''}</p>
</div></body></html>`;
}

const LOGIN_ERRORS = {
  expired: '登录请求已过期，请回到游戏重试。',
  already_approved: '该登录请求已经确认过。',
  invalid_username: '用户名长度需要为 2-32 个字符。',
  weak_password: '密码至少需要 3 个字符。',
  username_taken: '该用户名已被注册，请直接登录或换一个用户名。',
  bad_credentials: '用户名或密码不正确。'
};

function accountsPage({ users, requestId, message, error, platform }) {
  const rows = users.map((u) => {
    const created = u.createdAt ? new Date(u.createdAt).toISOString().slice(0, 19).replace('T', ' ') : '';
    return `<div class="user">
<div class="user-head"><b>${escapeHtml(u.username)}</b> <span class="hint">昵称：${escapeHtml(u.name)} · ID：${escapeHtml(u.id)} · 创建：${escapeHtml(created)} · ${u.hasPassword ? '已设置密码' : '未设置密码'}</span></div>
<form method="post" action="/accounts/update" class="inline">
<input type="hidden" name="userId" value="${escapeHtml(u.id)}">
<input type="hidden" name="requestId" value="${escapeHtml(requestId || '')}">
<label>用户名 <input type="text" name="username" maxlength="32" value="${escapeHtml(u.username)}"></label>
<label>昵称 <input type="text" name="displayName" maxlength="32" value="${escapeHtml(u.name)}"></label>
<button type="submit">保存修改</button>
</form>
<form method="post" action="/accounts/password" class="inline">
<input type="hidden" name="userId" value="${escapeHtml(u.id)}">
<input type="hidden" name="requestId" value="${escapeHtml(requestId || '')}">
<label>设置/重置密码 <input type="password" name="password" maxlength="64" placeholder="至少 3 个字符"></label>
<button type="submit" class="secondary">保存密码</button>
</form>
</div>`;
  }).join('\n');
  return `<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>PTCGL LAN Server · 账号管理</title>
<style>
body{font-family:system-ui,"Microsoft YaHei",sans-serif;background:#f2f4f8;margin:0;padding:32px;color:#1f2937}
.card{max-width:760px;margin:0 auto;background:#fff;border-radius:14px;padding:28px;box-shadow:0 8px 28px rgba(0,0,0,.08)}
h1{font-size:20px;margin:0 0 8px}h2{font-size:16px;margin:24px 0 8px}p{color:#4b5563;line-height:1.6}
label{display:inline-flex;flex-direction:column;font-size:12px;color:#374151;margin:6px 8px 6px 0;gap:4px}
input[type=text],input[type=password]{box-sizing:border-box;padding:8px 10px;border:1px solid #cbd5e1;border-radius:8px;font-size:14px;min-width:150px}
button{background:#2563eb;color:#fff;border:0;border-radius:8px;padding:8px 14px;font-size:14px;cursor:pointer}
button:hover{background:#1d4ed8}button.secondary{background:#64748b}button.secondary:hover{background:#475569}
.user{border:1px solid #e5e7eb;border-radius:10px;padding:12px 14px;margin:10px 0}
.user-head{margin-bottom:6px}.inline{display:inline-flex;align-items:flex-end;flex-wrap:wrap;margin-right:12px}
.msg{background:#ecfdf5;color:#065f46;padding:8px 12px;border-radius:8px;margin-bottom:12px}.err{background:#fef2f2;color:#b91c1c;padding:8px 12px;border-radius:8px;margin-bottom:12px}
.hint{font-size:12px;color:#6b7280}.meta{font-size:12px;color:#6b7280;word-break:break-all;margin-top:16px}
a{color:#2563eb}.bar{display:flex;justify-content:space-between;align-items:center;gap:12px;flex-wrap:wrap}
</style></head><body><div class="card">
<div class="bar"><h1>账号管理</h1><div>${requestId ? `<a href="/login?requestId=${encodeURIComponent(requestId)}">返回游戏登录页</a>` : ''}</div></div>
<p>此页面管理局域网服务器上的账号：可修改用户名/昵称、设置或重置密码，也可以直接注册新账号。每个账号的卡组、资料与排位按账号 ID 独立保存；除超级账号 hanlu1215 外均按新账号规则开始。</p>
${message ? `<div class="msg">${escapeHtml(message)}</div>` : ''}
${error ? `<div class="err">${escapeHtml(error)}</div>` : ''}
<form method="post" action="/accounts/register" class="inline">
<input type="hidden" name="requestId" value="${escapeHtml(requestId || '')}">
<label>新用户名 <input type="text" name="username" maxlength="32" placeholder="2-32 个字符"></label>
<label>昵称（可选）<input type="text" name="displayName" maxlength="32" placeholder="留空使用用户名"></label>
<label>密码 <input type="password" name="password" maxlength="64" placeholder="至少 3 个字符"></label>
<button type="submit">注册新账号</button>
</form>
<h2>已有账号（${users.length}）</h2>
${rows || '<p class="hint">还没有账号，请先注册。</p>'}
<p class="meta">${platform ? 'platform: ' + escapeHtml(platform) : ''}</p>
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
      if (log) log.info(`game login requested requestId=${login.requestId} -> /login?requestId=${encodeURIComponent(login.requestId)}`);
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
      const pending = store.getPending(requestId);
      if (!pending) {
        sendText(res, 410, '登录请求不存在或已过期，请回到游戏重新发起登录。');
        return true;
      }
      if (config && config.autoApproveLogin) {
        const result = store.approveLogin(requestId, config.defaultPlayerName || 'LAN Trainer');
        if (result.ok) {
          if (log) log.info(`login auto-approved on page visit requestId=${requestId} as "${result.user.name}"`);
          sendText(res, 200, approvedPage(result.user), 'text/html; charset=utf-8');
        } else {
          sendText(res, 410, '登录请求已过期，请回到游戏重试。');
        }
        return true;
      }
      sendText(res, 200, loginPage({ requestId, platform }), 'text/html; charset=utf-8');
      return true;
    }

    if (path === '/login' && req.method === 'POST') {
      const raw = (await readBody(req, 16 * 1024)).toString('utf8');
      const params = new URLSearchParams(raw);
      const requestId = params.get('requestId') || '';
      const mode = params.get('mode') || '';
      let input;
      if (mode === 'register' || mode === 'login') {
        input = {
          mode,
          username: params.get('username') || '',
          password: params.get('password') || '',
          displayName: params.get('displayName') || ''
        };
      } else {
        // Backward-compatible nickname-only approval form.
        input = params.get('name') || 'LAN Trainer';
      }
      const result = store.approveLogin(requestId, input);
      if (result.error === 'expired') {
        sendText(res, 410, LOGIN_ERRORS.expired);
      } else if (result.error === 'already_approved') {
        sendText(res, 409, LOGIN_ERRORS.already_approved);
      } else if (result.error) {
        const message = LOGIN_ERRORS[result.error] || '登录失败，请重试。';
        const pending = store.getPending(requestId);
        if (pending) {
          sendText(res, 400, loginPage({ requestId, error: message, mode }), 'text/html; charset=utf-8');
        } else {
          sendText(res, 400, message);
        }
      } else {
        if (log) log.info(`approve login request ${requestId} (${typeof input === 'object' ? input.mode : 'name'}) as "${result.user.name}" (${result.user.id})`);
        sendText(res, 200, approvedPage(result.user), 'text/html; charset=utf-8');
      }
      return true;
    }

    if (path === '/accounts' && req.method === 'GET') {
      const requestId = url.searchParams.get('requestId') || '';
      const platform = url.searchParams.get('platform') || '';
      sendText(res, 200, accountsPage({ users: store.listUsers(), requestId, platform }), 'text/html; charset=utf-8');
      return true;
    }

    if (path === '/accounts/register' && req.method === 'POST') {
      const params = new URLSearchParams((await readBody(req, 16 * 1024)).toString('utf8'));
      const requestId = params.get('requestId') || '';
      const result = store.createUser(params.get('username') || '', params.get('password') || '', params.get('displayName') || '');
      if (result.error) {
        sendText(res, 400, accountsPage({ users: store.listUsers(), requestId, error: LOGIN_ERRORS[result.error] || '注册失败，请重试。' }), 'text/html; charset=utf-8');
      } else {
        if (log) log.info(`account created via /accounts as "${result.user.username}" (${result.user.id})`);
        sendText(res, 200, accountsPage({ users: store.listUsers(), requestId, message: `已注册账号 ${result.user.username}，现在可以返回登录页登录。` }), 'text/html; charset=utf-8');
      }
      return true;
    }

    if (path === '/accounts/update' && req.method === 'POST') {
      const params = new URLSearchParams((await readBody(req, 16 * 1024)).toString('utf8'));
      const requestId = params.get('requestId') || '';
      const result = store.updateUser(params.get('userId') || '', {
        username: params.get('username') || '',
        displayName: params.get('displayName') || ''
      });
      if (result.error) {
        sendText(res, 400, accountsPage({ users: store.listUsers(), requestId, error: LOGIN_ERRORS[result.error] || '修改失败，请重试。' }), 'text/html; charset=utf-8');
      } else {
        if (log) log.info(`account updated: ${result.user.id} username="${result.user.username}" name="${result.user.name}"`);
        sendText(res, 200, accountsPage({ users: store.listUsers(), requestId, message: `已保存账号 ${result.user.username} 的修改。` }), 'text/html; charset=utf-8');
      }
      return true;
    }

    if (path === '/accounts/password' && req.method === 'POST') {
      const params = new URLSearchParams((await readBody(req, 16 * 1024)).toString('utf8'));
      const requestId = params.get('requestId') || '';
      const result = store.setPassword(params.get('userId') || '', params.get('password') || '');
      if (result.error) {
        sendText(res, 400, accountsPage({ users: store.listUsers(), requestId, error: LOGIN_ERRORS[result.error] || '保存密码失败，请重试。' }), 'text/html; charset=utf-8');
      } else {
        if (log) log.info(`account password updated: ${result.user.id}`);
        sendText(res, 200, accountsPage({ users: store.listUsers(), requestId, message: `已为账号 ${result.user.username} 保存密码。` }), 'text/html; charset=utf-8');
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

# PTCGL 局域网私服（NAS / Debian）· 独立项目

面向 **Pokémon TCG Live** 的局域网社区服务器项目，独立于主汉化 Mod，放在本目录中。

> **当前状态（Phase 1 + Phase 2 探索，2026-12-17）**：已完成可部署、带自动测试的服务端基础——
> 服务目录 `services.json`、PartyBar 兼容的账号登录流程（浏览器批准 + 轮询 + refresh/access token + profile + 撤销）、
> 路由发现、WebSocket + STOMP 中继/抓包日志、UDP 局域网发现、未知 API/STOMP 帧 JSONL 抓包（`data/capture/`）、
> Docker/Compose 与 Debian systemd 部署脚本。
> 客户端实验桥接 `client/PTCGL.LanBridge`（BepInEx 插件，加载 Quaxly.PartyConnector）已能让客户端访问本服并完成
> 一次浏览器登录批准，但受 BepInEx 自带 HarmonyX 2.9 与 Quaxly 插件（需 HarmonyX 2.16 的 `MethodType.Async`）差异影响，
> SDK 初始化阶段仍有一项补丁无法应用；同时服务端还需实现 `POST /api/account/v1/external/token/register` 等接口。
> **因此目前在游戏里还不能完成登录并开始局域网对战**。完整协议映射与发现见 [docs/protocol-analysis.md](docs/protocol-analysis.md)。

## 目录结构

```text
ptcgl-lan-server/
├── server/                  # Node.js 服务端（无第三方依赖，Node >= 18）
│   ├── src/
│   │   ├── index.js         # 入口（HTTP/HTTPS + WebSocket + UDP 发现）
│   │   ├── app.js           # 可测试的 createApp()
│   │   ├── account.js       # /api/game/login、/login 批准页、/api/user/*
│   │   ├── services.js      # services.json、routing/route、health、CDN 占位
│   │   ├── websocket.js     # 最小 RFC6455 WebSocket 服务实现
│   │   ├── stomp.js         # STOMP 帧解析/编码与订阅广播
│   │   ├── store.js         # 内存账号/会话/令牌存储
│   │   ├── lan.js           # UDP 47820 发现应答与广播
│   │   ├── config.js / logger.js / http-util.js
│   ├── test/server.test.js  # node:test 自动测试（5 项）
│   └── config.example.json  # 示例配置
├── deploy/
│   ├── Dockerfile
│   ├── docker-compose.yml   # NAS Docker 部署（推荐）
│   ├── ptcgl-lan-server.service  # Debian systemd 单元
│   └── install-debian.sh    # Debian 11/12 一键安装脚本（systemd）
├── docs/protocol-analysis.md # 客户端网络协议与社区服契约分析（Phase 2 依据）
└── client/README.md         # 客户端重定向说明（待 Phase 2 实现）
```

## 在 Debian NAS 上部署

### 方式 A：Docker Compose（推荐，不污染 NAS 系统依赖）

```bash
cd ptcgl-lan-server/deploy
cp ../server/config.example.json ./config.json
# 编辑 config.json：设置 publicUrl（NAS 局域网地址）、port（如 8443）、tls 等
mkdir -p certs data
docker compose up -d --build
docker compose logs -f
docker compose ps        # 应显示 healthy（容器内置 /health 健康检查）
```

- 默认容器端口 8080，可通过环境变量 `PTCGL_LAN_PORT` 修改（compose 同时用该变量映射宿主端口）；
- 数据卷 `./data:/app/data` 保存运行期抓包（`/app/data/capture/http.jsonl`、`stomp.jsonl`）；
- 配置卷 `./config.json:/app/config.json:ro`、证书卷 `./certs:/app/certs:ro`；
- 真实客户端要求 HTTPS/WSS，见下方“TLS 证书”；
- 也可不用 compose：`docker build -f deploy/Dockerfile -t ptcgl-lan-server:0.1.0 .` 后 `docker run -d --name ptcgl-lan-server -p 8080:8080 -e PTCGL_LAN_PORT=8080 -e PTCGL_LAN_DISCOVERY=0 -v $PWD/deploy/data:/app/data ptcgl-lan-server:0.1.0`。
- 本开发机编写时 Docker daemon 未运行，容器镜像未在本机实际构建验证；服务端代码本身已用 Node 测试套件验证（见下）。

### 方式 B：systemd（Debian 11/12 直接跑 Node）

```bash
sudo bash deploy/install-debian.sh 8443
# 安装到 /opt/ptcgl-lan-server，配置 /etc/ptcgl-lan/config.json，日志：
journalctl -u ptcgl-lan-server -f
```

安装脚本会从 Debian 仓库安装 `nodejs`（需 >= 18），创建系统用户 `ptcgl-lan` 并启用服务。

### TLS 证书（非 loopback 必需）

客户端社区策略（`AccountClient.CanSendCredentials`）要求账号/API 地址在非 loopback 下必须是 HTTPS，
WebSocket 必须是 WSS。局域网可生成带 IP SAN 的自签名证书：

```bash
openssl req -x509 -newkey rsa:2048 -nodes -days 3650 \
  -keyout certs/lan-key.pem -out certs/lan-cert.pem \
  -subj "/CN=ptcgl-lan" \
  -addext "subjectAltName=IP:192.168.1.10,DNS:ptcgl-lan.local"
```

然后在 `config.json` 中设置：

```json
{
  "port": 8443,
  "publicUrl": "https://192.168.1.10:8443",
  "tls": { "certFile": "/app/certs/lan-cert.pem", "keyFile": "/app/certs/lan-key.pem" }
}
```

客户端机器需要信任该 CA（或由后续的客户端补丁处理证书校验）。`publicUrl` 为空时会自动取 NAS 的第一个非回环 IPv4。

## 配置项（`config.json`）

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `serverName` | `PTCGL LAN Server` | 局域网发现广播与 routing `host` 显示名 |
| `partyId` | `lan` | 社区服标识（客户端 `X-Party-Server-Id` 头） |
| `bind` / `port` | `0.0.0.0` / `8080` | 监听地址；Docker 示例用 8443 |
| `publicUrl` | 空（自动） | 客户端访问本服的基址，如 `https://192.168.1.10:8443` |
| `tls.certFile` / `tls.keyFile` | 空 | 同时配置则启用 HTTPS + WSS |
| `discoveryEnabled` / `discoveryPort` | `true` / `47820` | UDP 局域网发现 |

环境变量：`PTCGL_LAN_PORT`、`PTCGL_LAN_BIND`、`PTCGL_LAN_PUBLIC_URL`、`PTCGL_LAN_CONFIG`、
`PTCGL_LAN_TLS_CERT`、`PTCGL_LAN_TLS_KEY`、`PTCGL_LAN_DISCOVERY=0`、`PTCGL_LAN_DEBUG=1`。

## 已实现接口

- `GET /services.json` → `{ cdn, api, account }`
- `POST /api/game/login` → `{ requestId, pollSecret, loginUrl, expiresAt, intervalSeconds }`
- `GET /login?requestId=...` → 浏览器批准页；`POST /login`（表单 `requestId`、`name`）批准登录
- `POST /api/game/login/poll` → `202` 等待 / `200 { refreshToken }` / `410` 过期
- `POST /api/user/token`（Bearer refresh）→ `{ accessToken, expiresAt }` / `401 UNAUTHENTICATED`
- `GET /api/user/profile`（Bearer access）→ `{ id, name }`
- `DELETE /api/user/session`（Bearer refresh）→ `204`
- `POST /api/user/v1/external/routing/route` → `{ host, serviceGroup, apiEndpoint, socketEndpoint, region }`
- `GET /cdn/rainier/GameSettings/<version>/GameSettings.json` → 占位 `{ data: {...} }`
- `GET /health`、`GET /api/lan/info`、`GET /api/lan/debug/stomp`、`GET /api/lan/debug/capture`
- 未实现的 `/api/*` 请求会返回 404 并把方法/路径/脱敏请求头/请求体前 1KB（Base64）写入 `data/capture/http.jsonl`；
  STOMP `CONNECT`/`SEND` 帧概要写入 `data/capture/stomp.jsonl`，供 Phase 2 对齐真实客户端协议
- WebSocket `/ws`（STOMP：`CONNECT`/`CONNECTED`、`SUBSCRIBE`、`UNSUBSCRIBE`、`SEND` 同 destination 广播、`DISCONNECT`、`RECEIPT`）
- UDP `47820`：收到 `PTCGL_LAN_DISCOVER` 返回服务信息；每 5 秒广播一次服务信息

## 本地运行与测试

```bash
cd server
node src/index.js          # 默认 http://<LAN-IP>:8080
# 或指定端口/关闭 UDP 发现：
PTCGL_LAN_PORT=18080 PTCGL_LAN_DISCOVERY=0 node src/index.js
node --test                # 运行自动测试（需 Node 22+，用到内置 WebSocket 客户端）
```

已通过测试（Node v24.21.0）：服务目录、完整账号登录流程、路由返回同源 api/ws、STOMP 双客户端订阅广播、
STOMP 含 NUL 字节的二进制 body 解析、未知 API 请求抓包，共 6 项全部通过。

### 实验性客户端桥接（Phase 2）

`client/PTCGL.LanBridge/` 是一个 BepInEx 插件，把 `Quaxly.PatchRuntime.dll` 与 `Quaxly.PartyConnector.Core.dll`
（来自本机安装的 QuaxlyTCG）加载到 BepInEx 中，并把 `services` 指向本服（默认 `http://127.0.0.1:18080/services.json`，
配置在 `BepInEx/config/ptcgl.lan.bridge.cfg`）。构建脚本：`client/build-lanbridge.ps1`。

当前实测进度：PartyConnector 67 个补丁类中 66 个成功应用，客户端已向本服发起登录并在浏览器批准后命中
`POST /api/account/v1/external/token/register`（FlatBuffers，已抓包）；剩余 1 个类
`PlatformSetupPatch.AuthCallPatch` 需要 HarmonyX 2.16 的 `MethodType.Async`，BepInEx 自带 HarmonyX 2.9 无法应用，
正在作为下一步解决项。测试用 BepInEx 文件已从游戏目录清理。

## Phase 2 路线图（实现真正可对战的局域网私服）

1. **抓包与契约补全**：用客户端补丁把游戏重定向到本服（`services.json` + `partyId`，参考
   `Quaxly.PartyConnector` 的 Patch 点：`PlatformRainierClient.Setup`、`HttpRouter`、`WebsocketWrapper`、
   `GameSettingsEndpointSettings.GetConfigPath` 等），记录所有未实现的 REST 路径与 STOMP `SEND` 消息名/FlatBuffers 结构。
2. **完整 REST API**：profile、卡组、库存（`/user/v1/...` 等）、配置文档、本地化表、卡牌数据库与卡图清单，
   可按需从官方 CDN/API 代理缓存，或提供局域网最小数据集。
3. **FlatBuffers 协议编解码**：直接复用 `ClientNetworking.dll` 里的 FlatBuffers 生成代码（或按 `.fbs` 重生成），
   实现 `ServerMessage` / `MatchCreated` / `PlayerSelection` / `MatchOperationResult` 等。
4. **匹配与对战服**：实现匹配队列/房间（局域网可做“创建房间号 + 好友加入”）；规则引擎有两条路线：
   - 方案 A：在 NAS 上用 .NET/Mono 承载 `MatchLogic.dll`（需补齐依赖/Unity 兼容层）作为权威引擎；
   - 方案 B：由客户端补丁复用游戏内 `OfflineClient`/`OfflineMessageHandler` 的本地引擎，通过本服做锁定步同步（需要处理随机种子与确定性）。
5. **客户端重定向/组网补丁**：在 `PTCGL.ChineseMod` 或独立插件里把社区服地址指向 NAS，处理证书信任、
   登录页、WebSocket 头与 `X-Party-Server-Id`；另可配合本服 UDP 发现自动找 NAS。
6. **验证**：2 台局域网机器 + 同一 NAS，完成登录 → 组卡 → 建房/匹配 → 完整对局 → 断线重连 → 结算。

## 说明

- 本目录仅做局域网内自建服务，不修改官方服务器、不绕过付费/账号安全；请使用正版游戏并仅在局域网自用。
- 第三方 Mod 与自建服可能违反游戏用户协议，风险自行评估。
- 协议分析基于本地安装的 Quaxly 插件与游戏程序集的反编译，仅用于互操作性研究；未复制其服务器实现（不存在公开实现）。

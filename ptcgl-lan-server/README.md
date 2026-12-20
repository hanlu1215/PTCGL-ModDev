# PTCGL 局域网私服（NAS / Debian）· 独立项目

面向 **Pokémon TCG Live** 的局域网社区服务器项目，独立于主汉化 Mod，放在本目录中。

> **交付形态**：一个 Docker 服务端（镜像 `ghcr.io/hanlu1215/ptcgl-lan-server:latest`，根目录提供 `docker-compose.yml`）
> + 一个 Windows 绿色客户端压缩包 `dist/PTCGL.Client-0.5.2.zip`（同一管理器内含“仅汉化 + 代理”与“汉化 + 自建私服”两种模式，
> 均可一键安装 / 一键卸载，私服地址与离线 / 在线卡图来源可在管理器中修改并保存）。

> **当前状态（Phase 2 可用版，2026-12-20）**：客户端已能完整注册 / 登录并进入游戏主界面、组卡与浏览卡牌：
> - 服务端提供 PartyBar 兼容的账号流程（浏览器页面注册 / 登录、轮询、refresh/access token、profile、撤销）；
> - 账号、会话、SDK 安装映射、玩家资料、卡组 / 外观收藏、用户设置全部保存到 `data/`，重启服务器后仍保留；
> - 超级账号仅 `hanlu1215`：训练家等级 100 / 声望 9、对战通行证 100 级、货币资源拉满；
>   其他账号按新账号规则开始（等级 1、声望 0、经验 0、真实排位初始分，赠送初始热门卡组与默认装扮）；
>   旧版本遗留的非超级账号数据会在首次加载时自动重置一次（例如 `SYSU_LYC`）；
> - 客户端补丁（Quaxly PartyConnector 库存解锁）让所有账号全部卡牌 / 卡组 / 个性化资源解锁；
> - 标准赛制采用国服赛制标记 **G / H / I / J**（在官方规则基础上加入 G 标）；
> - 已屏蔽活动 / 新闻弹窗（新闻页清空、纪念赠礼与联盟奖励标记为已领取、欢迎弹窗已读）；
> - 客户端附带简体中文汉化插件（界面、卡牌文本、中文字体与卡图汉化）；
> - 服务端镜像官方 CDN 资源（首次访问自动下载并缓存到 `data/content/`），内置配置文档缓存种子与本地化 gzip 种子；
> - 好友系统已接通（申请 / 同意 / 拒绝 / 拉黑、STOMP 好友列表与在线状态）；
> - 库存接口 `inventory/get` 返回全部系列卡牌 + 全部头像装扮 + 卡套/卡盒/硬币物品，不含补充包/对战盒物品
  （避免客户端去加载种子缓存里不存在的 `booster-master-*` 配置文档而卡在主菜单加载界面）；
- 好友对战 / 匹配对局由容器内置的 Quaxly.Party 对局引擎（.NET 10 子进程）承载：挂载 `rainier-data` 与
>   客户端 `Managed` 程序集后，STOMP `/ws` 自动代理到 Quaxly.Party `/connect`，好友挑战发出邀请、接受后创建权威对局，
>   支持普通匹配队列、断线恢复与游戏服务查询校验；
> - “测试卡组”单机 AI 对战已可进入并完成基本回合流程，挂载真实 `rainier-data` 后客户端自动改用官方卡牌定义与规则数据；
>   v0.5.1 起服务端每次从 43 套当前强势 / 官方 60 张卡组中随机选择 AI 卡组，客户端 `LanBridge` 会优化 AI 出牌顺序、
>   首发选择、招式选择与每回合操作次数（补丁不兼容时自动回退原始 AI）；
>   未挂载 `rainier-data` / `managed` 时退回内置 STOMP 简易流程（好友挑战给出“尚未接入”提示）。

## 目录结构

```text
ptcgl-lan-server/
├── docker-compose.yml       # 一键部署（docker pull ghcr.io/hanlu1215/ptcgl-lan-server:latest）
├── server/                  # Node.js 服务端（无第三方依赖，Node >= 18）
│   ├── src/
│   │   ├── index.js         # 入口（HTTP/HTTPS + WebSocket + UDP 发现 + 配置缓存自解压）
│   │   ├── app.js           # 可测试的 createApp()
│   │   ├── account.js       # /api/game/login、/login 注册/登录页、/admin/* 管理员登录、/accounts、/api/user/*
│   │   ├── admin-auth.js    # 管理员会话（Cookie）与 scrypt 凭据校验（仅管理员可管理账号）
│   │   ├── services.js      # services.json、路由、配置文档、GameSettings、收藏/资料/钱包/查询等 API
│   │   ├── content.js       # /cdn/* 本地种子 + 上游官方 CDN 镜像缓存
│   │   ├── player-store.js  # 分账号持久化（profile、userData、collections）
│   │   ├── store.js         # 账号 / 密码 / 会话令牌持久化（accounts.json）
│   │   ├── sdk-auth.js      # SDK token/register|auth|refresh|login（FlatBuffers TokenResponse + JWT）
│   │   ├── flatbuffer-util.js / flatbuffer-writer.js  # 请求解析与响应编码
│   │   ├── websocket.js / stomp.js  # RFC6455 WebSocket + STOMP（心跳回包带服务器时间；无对局引擎时回退）
│   │   ├── party-sidecar.js # Quaxly.Party .NET 对局引擎子进程、loopback Account API 与 WebSocket 代理
│   │   ├── seed-data.js     # 首次启动解压 config-cache 种子
│   │   ├── lan.js           # UDP 47820 发现应答与广播
│   │   └── config.js / logger.js / http-util.js
│   ├── seed/                # 内置种子：config-cache.tar.gz、本地化 gzip 表、game-data-base.json（基础规则/动作）
│   ├── test/server.test.js  # node:test 自动测试（20 项）
│   └── config.example.json
├── client/                  # 私服桥接插件源码与构建脚本
│   ├── PTCGL.LanBridge/     # BepInEx 桥接插件（Quaxly PartyConnector + 国服 G 标 + 测试卡组离线 CardSource + OfflineAI 难度增强）
│   ├── build-lanbridge.ps1
│   └── README.md
├── deploy/
│   ├── Dockerfile           # ghcr.io/hanlu1215/ptcgl-lan-server 镜像构建文件
│   ├── docker-compose.yml   # 从源码构建镜像（开发用）
│   ├── ptcgl-lan-server.service
│   └── install-debian.sh
├── docs/protocol-analysis.md
└── ../.github/workflows/docker-publish.yml  # 推送 main 时自动构建并发布镜像到 GHCR
```

客户端管理器源码位于仓库根目录 `tools/PTCGL.ModManager/`，打包脚本为 `scripts/package-release.ps1`。

## 部署服务端（Docker，推荐）

> **从零完整部署（含离线资源包解压、TLS 证书、`.env`、启动验证、客户端设置与故障排查）请直接看 [DEPLOY.md](DEPLOY.md)。**
> **客户端各按钮、两种模式、卡图来源、测试卡组 AI、命令行与排查请看 [../docs/CLIENT_USAGE.md](../docs/CLIENT_USAGE.md)。**

### 方式 A：直接拉取镜像 + docker compose（NAS / Debian 推荐）

镜像发布在 GitHub Container Registry：`ghcr.io/hanlu1215/ptcgl-lan-server:latest`。

```bash
# 1. 在 NAS/服务器准备目录，并复制本仓库的 ptcgl-lan-server/docker-compose.yml 到这里
mkdir -p /srv/ptcgl-lan-server && cd /srv/ptcgl-lan-server
# 把 docker-compose.yml 放到当前目录

# 2. 直接编辑 docker-compose.yml 中的地址与端口（无需额外 .env 文件）：
#    environment:
#      PTCGL_LAN_PORT: "19240"
#      PTCGL_LAN_PUBLIC_URL: "http://192.168.100.107:19240"   # 改成 NAS/服务端实际局域网 IP
#    ports:
#      - "19240:19240/tcp"
#    超级管理员凭据二选一：
#      a) 复制同目录 .env.example 为 .env，修改其中 PTCGL_LAN_ADMIN_PASSWORD；
#      b) 或直接在 docker-compose.yml 的 environment 填写 PTCGL_LAN_ADMIN_USERNAME/PASSWORD。
#    密码留空时使用镜像内置随机密码。

# 3. 拉取并启动
docker compose pull
docker compose up -d
docker compose ps          # 应显示 healthy（容器内置 /health 健康检查）
docker compose logs -f
```

- 也可以直接 `docker pull ghcr.io/hanlu1215/ptcgl-lan-server:latest` 后使用 `docker run`；推荐仍用 compose 管理数据卷与端口。
- 数据卷 `./data:/app/data` 保存账号、玩家数据、配置缓存、CDN 镜像与抓包：
  - `accounts.json`、`sdk-accounts.json`、`players/<账号GUID>.json`（重启保留）
  - `config-cache/`（首次启动自动从镜像内置种子解压，约 790 份官方配置文档）
  - `content/`（本地化表种子 + 从官方 CDN 镜像缓存的内容）
  - `capture/http.jsonl`、`capture/stomp.jsonl`（`PTCGL_LAN_CAPTURE=1` 时启用）
- 常用 compose 命令：
  - 更新：`docker compose pull && docker compose up -d`
  - 停止：`docker compose stop`；重新启动：`docker compose start`
  - 查看日志：`docker compose logs -f`
  - 卸载容器（保留数据）：`docker compose down`；彻底清空数据再删除 `./data`
- 局域网自玩默认使用 HTTP：客户端 LanBridge 已对 loopback 与私有网段（10/8、172.16/12、192.168/16 等）放行 HTTP。
  如需对公网或域名提供访问，建议启用 HTTPS/WSS（把证书放到 `./certs/`，并设置
  `PTCGL_LAN_PUBLIC_URL`、`PTCGL_LAN_TLS_CERT`、`PTCGL_LAN_TLS_KEY`，见下方“TLS 证书”）。

### 方式 B：从源码构建 Docker 镜像（开发用）

```bash
cd ptcgl-lan-server/deploy
cp ../server/config.example.json ./config.json
# 编辑 config.json：设置 publicUrl（NAS 局域网地址）、port（如 8443）、tls 等
mkdir -p certs data
docker compose up -d --build
docker compose logs -f
```

镜像名与发布镜像一致为 `ghcr.io/hanlu1215/ptcgl-lan-server:latest`。推送到 `main` 分支后，
`.github/workflows/docker-publish.yml` 会在 GitHub Actions 中自动重新构建并发布该镜像，也可以手动触发 workflow_dispatch。

### 方式 C：systemd（Debian 11/12 直接跑 Node，可选）

```bash
sudo bash deploy/install-debian.sh 8080
# 安装到 /opt/ptcgl-lan-server，配置 /etc/ptcgl-lan/config.json，数据 /var/lib/ptcgl-lan
journalctl -u ptcgl-lan-server -f
```

安装脚本会从 Debian 仓库安装 `nodejs`（需 >= 18），创建系统用户 `ptcgl-lan` 并启用服务；
`server/seed` 会一并复制，首次启动自动解压配置缓存。

### TLS 证书（非 loopback 必需）

客户端社区策略要求账号/API 地址在非 loopback 下必须是 HTTPS，WebSocket 必须是 WSS。
局域网可生成带 IP SAN 的自签名证书，并在 Windows 客户端把证书导入“受信任的根证书颁发机构”：

```bash
openssl req -x509 -newkey rsa:2048 -nodes -days 3650 \
  -keyout certs/lan-key.pem -out certs/lan-cert.pem \
  -subj "/CN=ptcgl-lan" \
  -addext "subjectAltName=IP:192.168.1.10,DNS:ptcgl-lan.local"
```

在根目录 `docker-compose.yml` 中直接修改 `environment` 与 `ports`（无需 `.env`）：

```yaml
environment:
  PTCGL_LAN_PORT: "8443"
  PTCGL_LAN_PUBLIC_URL: "https://192.168.1.10:8443"
  PTCGL_LAN_TLS_CERT: "/app/certs/lan-cert.pem"
  PTCGL_LAN_TLS_KEY: "/app/certs/lan-key.pem"
ports:
  - "8443:8443/tcp"
  - "47820:47820/udp"
```

`publicUrl` 为空时会自动取容器所在网络的第一个非回环 IPv4；在 Docker 桥接网络中通常是容器内网地址，
因此 **Docker 部署务必显式设置 `PTCGL_LAN_PUBLIC_URL`**。

## 客户端安装（Windows）：一个绿色压缩包，两种模式

客户端只分发一个绿色压缩包 `dist/PTCGL.Client-0.5.2.zip`（解压即用，不写注册表，设置与备份均在 exe 同目录）。
不需要单独运行安装程序；压缩包内含统一的管理器 `PTCGL.ClientManager.exe`、BepInEx、汉化插件、私服桥接插件、
精简《用户指引.txt》与许可文件（不包含开发文档）。完整使用说明见 [../docs/CLIENT_USAGE.md](../docs/CLIENT_USAGE.md)。

```text
PTCGL.Client-0.5.2/
├── PTCGL.ClientManager.exe      # 图形界面 + 命令行
├── 启动客户端管理器.cmd
├── 用户指引.txt
├── payload/
│   ├── bepinex/                 # BepInEx 5.4.23.6
│   ├── certs/                   # 随包 HTTPS 测试证书（如有）
│   └── plugins/
│       ├── PTCGL.ChineseMod/    # 简体中文汉化（界面 / 卡牌文本 / 字体 / 卡图）
│       └── LanBridge/           # 私服桥接（PTCGL.LanBridge + Quaxly PartyConnector 运行时）
├── LICENSE
├── THIRD-PARTY-NOTICES.md
└── licenses/
```

### 使用管理器（推荐）

1. 解压 `PTCGL.Client-0.5.2.zip` 到任意目录，关闭 Pokemon TCG Live；
2. 双击 `PTCGL.ClientManager.exe`（或 `启动客户端管理器.cmd`）。管理器会自动定位游戏目录，找不到时点“选择目录”；
3. 按需选择下面两种模式之一，点对应的 **一键安装**：
   - **模式一：仅汉化 + 代理**：填写代理地址 / 绕过域名，点“一键安装：汉化 + 代理”。游戏连接**官方服务器**并可走代理，
     界面与卡牌显示简体中文；如果之前装过私服桥接会自动移除。
   - **模式二：汉化 + 自建私服**：填写服务端地址（如 `http://192.168.100.107:19240/services.json` 或
     `https://<NAS-IP>:8443/services.json`），点“保存地址”，再点“一键安装：汉化 + 私服”。
     安装会写入 `BepInEx/config/ptcgl.lan.bridge.cfg` 并关闭代理，浏览器打开 `/login` 注册 / 登录私服账号。
4. 安装后点“启动游戏”（或直接运行 `Pokemon TCG Live.exe`）；
5. 不再需要时，在对应模式点 **一键卸载**：移除该模式的插件与配置，若没有其他 BepInEx 插件，同时移除管理器安装的 BepInEx，
   恢复官方原版。底部另有“彻底恢复官方原版”用于清理全部 BepInEx 文件（包括其他插件）。

管理器状态区会显示当前模式（“汉化 + 代理” / “汉化 + 自建私服” / “官方原版”）、已安装组件、已保存服务器地址与游戏内配置地址。
修改服务器地址后点“保存地址”即保存到 exe 同目录的 `settings.ini`，并同步写入 `ptcgl.lan.bridge.cfg`（重启游戏生效）。
安装 / 卸载 / 切换模式或启动游戏前，请先关闭游戏。

### 命令行（可选）

```powershell
.\PTCGL.ClientManager.exe --status
.\PTCGL.ClientManager.exe --install-localization http://127.0.0.1:7890 cdn.studio-prod.pokemon.com
.\PTCGL.ClientManager.exe --uninstall-localization
.\PTCGL.ClientManager.exe --install-private https://192.168.1.10:8443/services.json
.\PTCGL.ClientManager.exe --uninstall-private
.\PTCGL.ClientManager.exe --set-server https://192.168.1.10:8443/services.json
.\PTCGL.ClientManager.exe --restore-official
```

### 本地测试服地址

- 默认客户端服务器：`http://192.168.100.107:19240/services.json`（本机测试服：`http://127.0.0.1:18080/services.json`）
- NAS / 局域网：`http://192.168.100.107:19240/services.json`（LanBridge 已放行私有网段 HTTP；公网请用 HTTPS/WSS）
- 切换服务器：关闭游戏，在管理器模式二修改地址并“保存地址”，再启动游戏即可。

### 恢复官方原版（手动方式）

游戏本体文件不会被私服 / 汉化修改，所有功能都通过游戏目录下的 BepInEx 注入加载：

- **临时停用（保留文件以后可随时恢复）**：关闭游戏，把游戏根目录的 `winhttp.dll` 重命名为
  `winhttp.dll.disabled`，再启动游戏即可不加载 BepInEx、直接连接官方服务器；恢复时把文件名改回 `winhttp.dll`。
- **只停用私服、保留汉化**：关闭游戏，把 `BepInEx\plugins\LanBridge` 重命名为 `LanBridge.disabled`。
- **彻底恢复官方原版**：关闭游戏，删除游戏根目录下的 `winhttp.dll`、`winhttp.dll.disabled`、`doorstop_config.ini`、
  `.doorstop_version`、`BepInEx` 文件夹（以及 `preloader_*.log`）。不要删除 `Pokemon TCG Live.exe`、`Pokemon TCG Live_Data` 等官方文件；
  必要时在启动器/Steam 中执行“验证文件完整性”。
- 如果回到官方后活动/公告/规则缓存仍异常，可先备份再删除
  `%USERPROFILE%\AppData\LocalLow\pokemon\Pokemon TCG Live\config-cache` 与 `config-cache-local`，让游戏重新从官方下载缓存。

### 重新构建客户端压缩包

```powershell
powershell -File scripts\build.ps1
powershell -File ptcgl-lan-server\client\build-lanbridge.ps1
powershell -File scripts\package-release.ps1 -SkipBuild
```

> 汉化插件默认从 `https://p-locale.mivm.cn/windows/manifest.json` 拉取中文卡图包（界面与卡牌文字完全本地化，不依赖网络）；
> 可在 `BepInEx/config/ptcgl.zh-cn.mod.cfg` 修改 `CardImageManifestUrl` 或关闭 `EnableCardImageLocalization`。

## 真实卡牌定义与完整对战规则（rainier-data）

离线“测试卡组”客户端内置的简化 `CardSource` 只覆盖基础伤害和少量卡牌效果。要获得与官方/Quaxly 一致的完整物品、特性、特殊能量和规则判定，需要挂载真实 `rainier-data`：

```text
rainier-data/
├── card-carddefinitions/<set>/<cardID>.json   # 服务端原始卡牌定义（card-get-carddata 直接返回）
└── game-data/Standard.json 等                 # 对局规则与全局动作（game-get-gamedata 返回）
```

这些数据由 Quaxly 的 `Rainier.Fetcher` 从官方 gameserver 抓取（需要官方账号登录）。部署方式：

1. 把 `rainier-data` 目录放到 NAS 的 compose 同目录（与 `data`、`certs` 同级）；
2. `docker-compose.yml` 已包含：
   ```yaml
   environment:
     PTCGL_LAN_RAINIER_DATA_DIR: /app/rainier-data
   volumes:
     - ./rainier-data:/app/rainier-data:ro
   ```
3. `docker compose up -d --force-recreate`。服务端 `/api/lan/info` 会返回 `"cardDefinitionsAvailable": true`；
4. 新版客户端 `LanBridge` 会探测该值：发现真实卡牌定义后自动把 `SyntheticCardData` 置为 `false`，测试卡组改用真实 `CardSource` 与真实 `game-data`（日志出现 `server provides real card definitions (rainier-data); synthetic offline CardSource disabled.`）；
5. 若手动配置，可在 `BepInEx/config/ptcgl.lan.bridge.cfg` 设置 `SyntheticCardData = false`。

没有该目录时服务端自动回退到内置 `server/seed/game-data-base.json` 和客户端简化合成模式。

### 好友对战 / 匹配（managed 程序集）

真正的好友对战与匹配由 Quaxly.Party 在容器内作为 loopback 子进程运行对局引擎，需要游戏自带的 `Managed` 程序集（如 `MatchLogic.dll`）：

1. 把发布包里的 `dist/rainier-managed.zip` 上传到 NAS 的 compose 同目录并解压到 `./managed/`（解压后应直接看到 `MatchLogic.dll`）；
2. `docker-compose.yml` 已内置挂载：
   ```yaml
   environment:
     RAINIER_ASSEMBLY_PATH: /opt/rainier.assembly
   volumes:
     - ./managed:/opt/rainier.assembly:ro
   ```
3. 同时需要上文的 `./rainier-data`（`card-carddefinitions` + `game-data`），两者缺一时服务仍会启动，但好友对战会退回旧版提示；
4. 重启：`docker compose up -d --force-recreate`，日志出现
   `[party] match host ready (friend battles and online matchmaking enabled)` 即就绪；
   也可直接访问 `https://<服务器>:19240/api/lan/info`，确认 `"friendBattleAvailable": true`
   （`/api/lan/debug/party` 会显示 `available` 及实际 `managedDir` / `rainierDataDir`）。
   首次启动需建立卡牌索引（约十几秒到一分钟），之后复用 `./data/party/card-index.bin`。
   如果 `/ws` 连接仍出现在 `/api/lan/debug/stomp` 的 recent 中，说明请求没有进入对局引擎，
   通常是 `./managed/MatchLogic.dll` 或 `./rainier-data` 缺失，请检查容器日志里的 `[party] match host skipped` 行。
5. 账号规则：`hanlu1215` 为超级账号；其他账号按新账号（等级 1 / 0 经验 / 真实排位初值），
   但库存接口仍返回全部卡牌与头像/卡套等装扮物品（所有账号卡牌与装扮解锁）；
   旧非超级账号数据会一次性重置。旧版本损坏的 `outfit Male/Female` 收藏会在首次加载时自动修复，
   客户端误发空的装扮更新会被服务器忽略；`/collections/update` 不会保存在线牌组以外的空装扮。
6. 牌组设为“对战卡组”会通过 `player-setup-set-active-deck` / `player-unset-active-deck` 持久化到
   `data/players/<账号GUID>.json` 的 `profiles.player.activeDeckIDs`，重开游戏不再丢失。
7. 活动关闭：新闻、赠礼、收件箱定时消息均为空；新账号的 `me6-expansionchallenge` 标记欢迎已读且
   初始赠礼已领取，不再弹出“接受礼物”活动窗口。

## 测试卡组 AI（v0.5.1）

服务端处理 `offline-get-ai-customizations` 时，会从 `data/config-cache` 中构建强势卡组池并**每次随机选择一套**：

| 来源配置文档 | 数量 | 说明 |
| --- | --- | --- |
| `ai-decks_0.0.json` | 14 | 官方 AI 卡组（Dragapult ex、Mega Charizard X、Mega Lucario 等） |
| `me-battle-decks_0.0.json` | 6 | 当前版本对战卡组 |
| `bp-decks_0.0.json` | 20 | 当前对战通行证 / 赛事卡组（ME1–ME6、Mega Rayquaza、Mega Malamar、Mew ex、Sylveon ex、Zekrom ex、Reshiram ex、WCS Jellicent ex 等） |
| `sv-battle-decks_0.0.json` | 3 | 经典 SV 卡组（Gardevoir ex、Charizard ex、Dragapult ex） |

卡组池在首次请求时构建并缓存，所有卡组都会校验合计 60 张并去重；配置缺失时回退到保底卡组。
启动日志会出现 `AI deck pool built: 43 strong decks`，每次开局日志会出现
`AI test-deck selected random deck: <卡组 ID> (pool=43)`。
客户端 `LanBridge` 的 `OfflineAiTuning` 会同步增强内置 `OfflineAI` 的出牌难度（详见
[../docs/CLIENT_USAGE.md](../docs/CLIENT_USAGE.md)），补丁不匹配新版本时自动回退原始 AI。

## 游戏本体更新后的兼容性与处理

> **结论：不保证 Live 游戏本体更新后还能直接正常对战。** 当前客户端桥接、汉化插件、服务端与
> Quaxly.Party 对局引擎是按 **Pokémon TCG Live `1.45.1.1340455` / Unity `6000.3.5f2`** 适配的；
> 项目无法控制官方更新，因此更新后需要按下面流程验证和处理，不能把“现在能玩”当作自动兼容承诺。

### 更新后可能发生什么

| 官方更新内容 | 可能的表现 | 处理方向 |
| --- | --- | --- |
| 仅新增卡牌 / 活动 / 文本 / 资源配置 | 能登录和进入主菜单，但新卡缺数据、部分内容英文、新文档缺失时可能卡加载 | 更新配置缓存、`rainier-data`，重新安装客户端插件 |
| 小版本修复，账号 / STOMP / 对局协议未变 | 通常还能玩，但需重新验证登录、主菜单、库存、测试卡组和好友对战 | 按“更新后验证顺序”逐项确认 |
| 改动 Unity / BepInEx / Harmony 注入点或程序集结构 | 汉化或 `LanBridge` 加载失败、游戏闪退、无法进入登录页或主菜单 | 用新版管理器重装；等待 / 重新构建客户端插件与 `LanBridge` |
| 改动账号协议、STOMP/FlatBuffers 协议或路由接口 | 登录失败、主菜单报错、好友挑战提示“服务器出现意外错误” | 更新服务端镜像与客户端桥接，必要时用抓包定位新协议 |
| 改动 `Managed` 程序集（`MatchLogic.dll` 等）或规则数据 | 对局引擎无法启动、规则错误、卡牌效果异常、对局卡死或断线恢复失败 | 重新导出 `./managed`，更新 Quaxly.Party 对局引擎与 `./rainier-data` |

特别要注意：对局引擎会在容器内加载 `./managed` 中的游戏程序集，并读取 `./rainier-data` 的卡牌/规则数据。
**`./managed`、`./rainier-data`、客户端游戏本体三者必须尽量保持同一版本**；把新版本 `Managed` 和旧版
`rainier-data` 混用，轻则卡牌效果不对，重则对局直接报错或崩溃。

### 更新前先备份（强烈建议）

1. **游戏端**：更新前保留一份当前可用的游戏目录副本（至少包含 `Pokemon TCG Live.exe`、`Pokemon TCG Live_Data/`
   和 `BepInEx/` 配置），以及当前可用的客户端压缩包；不要在唯一能正常对战的电脑上直接升级而不留退路。
2. **服务端**：备份 NAS 部署目录的 `./data`（账号、卡组、玩家存档、配置缓存）、`./managed`、`./rainier-data`、
   `docker-compose.yml` 和 `.env`。给当前可用镜像打一个本地备份标签，方便回退：
   ```bash
   docker tag ghcr.io/hanlu1215/ptcgl-lan-server:latest \
     ghcr.io/hanlu1215/ptcgl-lan-server:backup-$(date +%Y%m%d)
   ```
   回退时在 `.env` 中设置 `PTCGL_LAN_IMAGE_TAG=backup-YYYYMMDD`，执行
   `docker compose up -d --force-recreate`（不要再执行 `pull` 覆盖备份标签）。
3. 有条件时先在另一台测试机 / 副本游戏目录验证新版本，确认好友对战与匹配能完整打一局后，再更新日常使用的目录。

### 更新后验证顺序

按顺序排查，尽量每次只改一个环节：

1. **先确认官方客户端本身能启动**：在管理器点“彻底恢复官方原版”临时停用 BepInEx；如果官方原版都启动不了，
   是游戏更新未完成或文件损坏，先在启动器/Steam 验证文件完整性，不要先怀疑私服。
2. **重装客户端插件**：在管理器模式二点一次“一键安装：汉化 + 私服”，让新版游戏目录重新写入 BepInEx、汉化与
   `LanBridge`。查看 `<游戏目录>\BepInEx\LogOutput.log` 是否有插件加载错误或 Harmony 补丁找不到目标方法。
3. **登录与主菜单**：能进入 `/login` 并用账号登录；主菜单/卡组/库存不卡在“正在加载”。卡加载时看服务端日志里
   客户端请求了哪些配置文档或 `/cdn/` 路径，必要时打开抓包：在 `.env` 或 compose 设置
   `PTCGL_LAN_CAPTURE=1` 后重建容器，再访问 `/api/lan/debug/capture` 查看；排查完改回 `0`。
4. **单机“测试卡组”与卡牌效果**：确认抽卡、出牌、特性、伤害与回合切换正常。若明显规则错误，优先检查
   `./rainier-data` 和内置 `server/seed/game-data-base.json` 是否与新版 `MatchLogic.dll` 匹配。
5. **好友对战与匹配**：两个账号发起好友挑战并接受，确认能正常开局、完成回合和退出；再看
   `GET https://<服务器>:19240/api/lan/info` 是否返回 `"friendBattleAvailable": true`、
   `/api/lan/debug/party` 是否 `available: true`，容器日志是否有
   `[party] match host ready` 或 `[party] match host skipped`。如果 `/ws` 又出现在 `/api/lan/debug/stomp`
   的 recent 中，说明 WebSocket 没进入对局引擎，通常是对局引擎启动失败或 `managed` / `rainier-data` 不匹配。

### 确认不兼容时的处理步骤

1. **更新服务端镜像（如果有新版本）**：先备份（见上），再在 NAS 部署目录执行：
   ```bash
   docker compose pull
   docker compose up -d --force-recreate
   ```
   `./data` 中的账号、卡组与玩家资料会保留；升级日志用 `docker compose logs -f` 查看。
2. **更新客户端侧插件与桥接**：
   - 游戏本体更新后先重新执行管理器的“一键安装：汉化 + 私服”；若只是新版文本/卡名变化，汉化缺译会回退英文，
     通常不影响登录和对战；
   - 若 BepInEx 或 `LanBridge` 因新版 Unity / 程序集变化无法加载，需重新构建客户端组件后再打包：
     ```powershell
     powershell -ExecutionPolicy Bypass -File scripts\build.ps1
     powershell -ExecutionPolicy Bypass -File ptcgl-lan-server\client\build-lanbridge.ps1
     powershell -ExecutionPolicy Bypass -File scripts\package-release.ps1
     ```
     若官方改动过大，只能等待 BepInEx / 本项目适配新版本。
3. **重新导出 `./managed`**：从更新后的游戏目录
   `Pokemon TCG Live_Data/Managed/` 取程序集，按原布局更新到 NAS 的 `./managed/`（压缩包根目录直接是
   `MatchLogic.dll` 等 DLL，不要多套一层目录），然后重建容器。更换后建议备份并删除
   `./data/party/card-index.bin`，让对局引擎重新建立卡牌索引。
4. **更新 Quaxly.Party 对局引擎**：如果新版本 `MatchLogic.dll` 与当前内置的 Quaxly.Party 不兼容
   （日志报加载/反射/类型错误，或对局开始即崩溃），需要更新 `ptcgl-lan-server/party/` 下的 Quaxly.Party
   构建（上游与当前适配提交见 `party/README.md`），重新打包镜像后再试。若上游尚未适配，回退游戏版本通常比强行混用更可靠。
5. **重新抓取 `./rainier-data`**：新系列或规则变动需要用 Quaxly 的 `Rainier.Fetcher` 登录官方账号重新抓取
   `card-carddefinitions` 与 `game-data`，替换 NAS 的 `./rainier-data/` 并重建容器。没有该目录时只能回退到简化合成模式，
   不能代表完整规则。
6. **刷新配置缓存与 CDN 缓存**：
   - `./data/config-cache/` 是持久化目录，拉取新镜像不会自动覆盖已有缓存；如果新版客户端需要新系列 / 新规则配置文档，
     把旧缓存改名备份后启动包含新种子的镜像，让服务端重新解压 `server/seed/config-cache.tar.gz`，或把官方客户端
     新生成的 `config-cache` 内容同步过去；
   - `./data/content/` 是 `/cdn/` 资源镜像缓存。在线时未知资源会尝试从 `upstreamCdn` 拉取并缓存；如需强制刷新可备份后
     清理对应文件，完全离线部署则需要更新镜像内的 `server/seed/` 或手动补充缓存；
   - 不要为了清缓存删除 `./data/accounts.json` 和 `./data/players/`，否则会丢失账号与玩家存档。
7. **暂时无法适配时**：优先保留旧版游戏目录 + 旧 `./managed` + 旧 `./rainier-data` + 旧镜像标签，使用备份版本继续局域网对战；
   等新版客户端/桥接/对局引擎适配后再切回新版本。

### 私服的互联网依赖

- **核心功能不依赖官方服务器**：账号注册 / 登录、账号管理、玩家资料与卡组、库存 / 商城、配置文档、
  STOMP 通信、好友挑战、匹配与权威对局都由本机 NAS 上的 Node 服务端与容器内 Quaxly.Party 子进程完成，
  不向官方账号服务器或官方 gameserver 验证。
- **仍可能访问互联网的两处**：
  1. **CDN 内容镜像 `/cdn/`**：服务端默认把 `upstreamCdn` 指向官方 CDN
     `https://cdn.studio-prod.pokemon.com/`。如果客户端请求的本地化表、卡图包等资源在镜像种子和
     `./data/content/` 缓存中都没有，服务端会从官方 CDN 拉取并缓存；断网时仅这些缺失资源返回 404，
     已有缓存和种子仍可正常使用。要完全离线，可在 `docker-compose.yml` 中把
     `PTCGL_LAN_UPSTREAM_CDN` 设为空字符串（`PTCGL_LAN_UPSTREAM_CDN: ""`），并提前准备好
     `./data/content/` 与 `./data/config-cache/`（至少先用联网环境启动一次让资源进入缓存）。
  2. **汉化插件的中文卡图**：客户端默认从 Quaxly 兼容清单服务器
     `https://p-locale.mivm.cn/windows/manifest.json` 下载中文卡面资源包；不可达或缺失时自动回退英文卡图
     （首次加载可能有超时等待）。完全离线时可在 `BepInEx/config/ptcgl.zh-cn.mod.cfg` 关闭
     `EnableCardImageLocalization = false`，或把 `CardImageManifestUrl` 指向局域网内的兼容清单镜像。
- **配置文档不走上游**：`configdocument/get` / `getMultiple` 只读取 `./data/config-cache/`，不会从官方拉取；
  新版客户端需要的新配置文档必须更新该缓存（见上文第 6 步）。
- **启动器更新检查**：官方启动器 / Steam 的自动更新属于游戏平台行为，本项目无法控制；管理器直接启动
  `Pokemon TCG Live.exe`，不走官方启动器。

### 完全离线部署（本地资源包）

离线资源包已生成在本机 `dist/ptcgl-offline-pack/`，并打包为两个便于上传的压缩包（两者都解压到同一个
临时目录即可合并，合计约 4.2 GB）：
- `dist/ptcgl-offline-pack-core.zip`（约 1.3 GB）：配置文档、`rainier-data`、`managed`、官方非卡牌资源与清单；
- `dist/ptcgl-offline-pack-card-images.zip`（约 2.9 GB）：中文卡图镜像（31,696 个卡图包，已逐个校验 hash）；
- `dist/ptcgl-offline-pack.sha256`：两个压缩包的 SHA-256 校验值。

合并后的目录结构：

```text
ptcgl-offline-pack/
├── data/
│   ├── content/              # 服务端 /cdn/ 本地镜像（复制到 NAS 部署目录 data/content/）
│   │   ├── rainier/Content/StandaloneWindows64/1.45.1/
│   │   │   ├── <16 个日期分桶>/manifest_en_<分桶>
│   │   │   ├── <25 个本地化分桶>/en.gzip
│   │   │   ├── 10,494 个官方非卡牌 AssetBundle（头像/装饰/牌桌/卡套/卡盒/UI 等）
│   │   │   └── 313 个中文清单未收录的官方卡包兜底（零星 promo/特殊卡）
│   │   └── ptcgl-locale/windows/
│   │       ├── manifest.json            # 中文卡图清单镜像
│   │       └── bundles/<31,696 个卡图包> # 已按清单 hash 校验的中文卡图
│   └── config-cache/         # 790 份配置文档（合并到 NAS 部署目录 data/config-cache/）
├── rainier-data/             # 卡牌定义 + game-data（复制到 NAS 部署目录）
├── managed/                  # 游戏 1.45.1 的 Managed 程序集（复制到 NAS 部署目录）
└── README-OFFLINE.txt        # 简要部署说明与校验信息
```

#### 应用到 NAS

1. 把 `dist/ptcgl-offline-pack-core.zip` 和 `dist/ptcgl-offline-pack-card-images.zip` 上传并都解压到
   NAS 临时目录（例如 `/tmp/ptcgl-offline-pack`），同时把仓库最新的
   `ptcgl-lan-server/docker-compose.yml` 和 `.env.example` 复制到 NAS 部署目录。
2. 将资源合并到部署目录（下面假设为 `/srv/ptcgl-lan-server`）。**不要删除已有的
   `data/accounts.json`、`data/players/`、`data/social.json` 等玩家数据**：
   ```bash
   DEPLOY=/srv/ptcgl-lan-server
   mkdir -p "$DEPLOY/data/content" "$DEPLOY/data/config-cache" "$DEPLOY/rainier-data" "$DEPLOY/managed"
   cp -a /tmp/ptcgl-offline-pack/data/content/. "$DEPLOY/data/content/"
   cp -a /tmp/ptcgl-offline-pack/data/config-cache/. "$DEPLOY/data/config-cache/"
   cp -a /tmp/ptcgl-offline-pack/rainier-data/. "$DEPLOY/rainier-data/"
   cp -a /tmp/ptcgl-offline-pack/managed/. "$DEPLOY/managed/"
   ```
   Windows / NAS 文件管理器对应把 `data/content`、`data/config-cache` 放到部署目录的 `data/` 下，
   把 `rainier-data`、`managed` 放到与 `docker-compose.yml` 同级的目录。
3. 关闭服务端对外部 CDN 的访问：在部署目录 `.env` 中加入（留空表示不使用官方 CDN）：
   ```env
   PTCGL_LAN_UPSTREAM_CDN=
   ```
   （或直接把 `docker-compose.yml` 中的 `PTCGL_LAN_UPSTREAM_CDN` 改成 `""`）。然后重建容器：
   ```bash
   docker compose up -d --force-recreate
   ```
4. 在每台 Windows 客户端设置卡图资源来源：
   - **新版客户端管理器 0.5.2（推荐）**：解压 `dist/PTCGL.Client-0.5.2.zip`，在模式二下方把“卡图资源”选为
     `离线（局域网）`（写入 `<服务器地址>/cdn/ptcgl-locale/windows/manifest.json`）或 `在线（互联网）`
     （使用 `https://p-locale.mivm.cn/windows/manifest.json` 在线卡图源），点击后保存到
     `BepInEx\config\ptcgl.zh-cn.mod.cfg`，重启游戏生效。命令行等价：
     `PTCGL.ClientManager.exe --set-card-source offline` / `--set-card-source online`，或
     `--install-private <servicesUrl> offline|online`。切换前请先关闭游戏。
   - **旧版客户端或手动设置**：编辑 `<游戏目录>\BepInEx\config\ptcgl.zh-cn.mod.cfg`，把 `[CardImages]` 改为：
     ```ini
     [CardImages]
     EnableCardImageLocalization = true
     CardImageManifestUrl = https://172.25.5.156:19240/cdn/ptcgl-locale/windows/manifest.json
     ```
     如果服务端使用其他局域网地址，把域名/IP 换成实际地址（例如
     `https://192.168.100.107:19240/cdn/ptcgl-locale/windows/manifest.json`）。保存后重启游戏。

   离线包的中文卡图覆盖全部 31,696 个卡图包；使用离线模式时请保持 `EnableCardImageLocalization = true`
   并指向本机 NAS 清单，否则客户端会回退请求官方英文卡包，而离线包不含官方英文卡包，可能出现卡面缺失。
   “在线（互联网）”模式适合电脑能联网时使用 p-locale 在线中文卡图源。
5. 断开 NAS 和客户端的外网后验证：
   - 客户端能注册 / 登录、进入主菜单、组卡、进入测试卡组与好友对战；
   - `docker compose logs -f` 中不应再出现 `content mirror fetched ...` 或 `from upstream`；
   - `GET https://<服务器>:19240/api/lan/info` 中 `cardDefinitionsAvailable` 与
     `friendBattleAvailable` 均为 `true`；
   - 客户端 `BepInEx\LogOutput.log` 出现 `Chinese card image loaded`，且不再访问
     `p-locale.mivm.cn`。

> 说明：离线包面向“管理器模式二：汉化 + 私服”客户端；如果单独使用未装汉化插件的原版客户端，
> 还需额外镜像官方英文卡包，可按下方“游戏本体更新后的兼容性与处理”重新抓取。只使用本离线包时，
> 请不要再删除 `./data/content` 中的缓存；日后游戏本体更新后需重新制作对应版本的离线包。

资源完整性与中文卡图 hash 可用仓库脚本校验（在仓库根目录执行）：

```bash
node ptcgl-lan-server/scripts/verify-offline-content.mjs dist/ptcgl-offline-pack/data/content
# 应输出：OFFLINE CONTENT OK
```

### 官服更新客户端后，能否继续用旧客户端

- **可以继续在局域网私服用旧客户端，前提是旧客户端本体没有被覆盖。** 当前服务端不会向官方校验客户端版本，
  也不会强制客户端更新；只要保留旧版客户端完整目录，并保留与之配套的旧 `./managed`、`./rainier-data`、
  `./data` 和当前可用的服务端镜像旧标签，旧客户端仍可通过局域网私服登录、组卡、测试卡组、好友对战与匹配。
- **所有对战玩家需要使用同一版本的旧客户端**，并且服务端 `./managed` 要与该客户端版本一致；不要用新版客户端
  搭配旧 `./managed`，也不要让新旧客户端混连同一个对局引擎，否则可能协议不匹配、规则错误或对局异常。
- 旧客户端不会获得官方后续新增的卡牌、活动或平衡性更新；能否继续登录**官方服**由官方决定，与本私服无关。
- 防止旧版被覆盖：更新前把整个旧游戏目录复制到独立位置，管理器“选择目录”指向该旧目录并从管理器启动；
  不要在该目录上运行官方启动器的更新 / 文件校验。若旧客户端自身带强制更新且无法跳过，则旧版本无法继续使用，
  只能等待或完成新版客户端适配。
- 玩家账号、卡组与存档都在 `./data/` 中，旧客户端继续连接同一服务器即可沿用；不要随意用新版镜像覆盖旧镜像，
  建议保留 `backup-YYYYMMDD` 标签以便随时回退。

## 配置项（`config.json`）

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `serverName` | `PTCGL LAN Server` | 局域网发现与 routing `host` 显示名 |
| `partyId` | `lan` | 社区服标识（`X-Party-Server-Id` 头） |
| `bind` / `port` | `0.0.0.0` / `8080` | 监听地址与端口 |
| `publicUrl` | 空（自动） | 客户端访问基址，如 `https://192.168.1.10:8443` |
| `tls.certFile` / `tls.keyFile` | 空 | 同时配置则启用 HTTPS + WSS |
| `discoveryEnabled` / `discoveryPort` | `true` / `47820` | UDP 局域网发现 |
| `dataDir` | `server/data` | 持久化数据目录（Docker 为 `/app/data`） |
| `contentDir` | `<dataDir>/content` | CDN 镜像缓存目录 |
| `upstreamCdn` | `https://cdn.studio-prod.pokemon.com/` | 未命中本地种子/缓存时的上游内容源；设为空可完全离线 |
| `configCacheDir` | `<dataDir>/config-cache` | 官方配置文档缓存；不存在时自动解压 `server/seed/config-cache.tar.gz` |
| `autoApproveLogin` | `false` | 仅自动化测试用：访问 `/login` 时自动用默认昵称批准 |
| `defaultPlayerName` | `LAN Trainer` | 自动化登录 / 兜底昵称 |
| `gameVersion` | `1.45.1.1340455` | JWT 与 GameSettings 版本 |
| `rainierDataDir` | 空 | 真实卡牌定义与规则目录（Docker 为 `/app/rainier-data`） |
| `superAccounts` | `["hanlu1215"]` | 满级满资源超级账号用户名列表 |
| `partyDir` | 空 | Quaxly.Party 对局引擎目录（Docker 为 `/app/party`） |
| `partyPort` / `internalPort` | `5279` / `19242` | 对局引擎 loopback 端口 / 内部 Account 与 Console 端口 |
| `adminUsername` / `adminPassword`（或环境变量 `PTCGL_LAN_ADMIN_USERNAME` / `PTCGL_LAN_ADMIN_PASSWORD`） | 空 / 空（回退 `admin` + seed 随机密码） | 超级管理员凭据，可在 `docker-compose.yml` 的 `environment` 中直接设置；密码仅在内存中以 scrypt 哈希参与校验，不写入数据文件 |
| `managedDir` | 空 | 游戏 `Managed` 程序集目录（Docker 为 `/opt/rainier.assembly`） |
| `captureEnabled` | `true` | 未实现接口 / STOMP 抓包日志 |

环境变量：`PTCGL_LAN_PORT`、`PTCGL_LAN_BIND`、`PTCGL_LAN_PUBLIC_URL`、`PTCGL_LAN_CONFIG`、`PTCGL_LAN_DATA_DIR`、
`PTCGL_LAN_CONTENT_DIR`、`PTCGL_LAN_UPSTREAM_CDN`、`PTCGL_LAN_CONFIG_CACHE_DIR`、`PTCGL_LAN_TLS_CERT`、
`PTCGL_LAN_TLS_KEY`、`PTCGL_LAN_DISCOVERY=0`、`PTCGL_LAN_AUTO_APPROVE=1`、`PTCGL_LAN_CAPTURE=0`、
`PTCGL_LAN_RAINIER_DATA_DIR`、`PTCGL_LAN_SUPER_ACCOUNTS`、`PTCGL_LAN_PARTY_DIR`、`PTCGL_LAN_INTERNAL_PORT`、`RAINIER_ASSEMBLY_PATH`、
`PTCGL_LAN_ADMIN_USERNAME`、`PTCGL_LAN_ADMIN_PASSWORD`（超级管理员凭据，docker-compose.yml 已透传）。

## 账号与数据

- 登录页 `/login` 提供“登录已有账号”和“注册新账号”；密码使用 scrypt 加盐哈希保存；
- 账号管理页 `/accounts` 仅超级管理员可访问：未登录会跳转到 `/admin/login`，登录后使用 12 小时有效的
  HttpOnly、SameSite=Strict 会话 Cookie，退出登录会立即销毁会话；可查看所有账号、修改用户名 / 昵称、
  设置或重置密码、直接注册新账号；
- 管理员默认用户名为 `admin`，随机密码只在部署者本地保存明文，仓库/镜像仅包含 `server/seed/admin-credentials.json`
  中的 scrypt 加盐哈希（请勿提交明文密码）。推荐在 `docker-compose.yml` 的 `environment` 中配置
  `PTCGL_LAN_ADMIN_USERNAME` 与 `PTCGL_LAN_ADMIN_PASSWORD`，或把同目录 `.env.example` 复制为 `.env` 后修改其中密码
  （`.env` 已被 `.gitignore` 忽略，请勿提交）；修改后重建容器生效：
  `docker compose up -d --force-recreate`。优先级为：环境变量（compose/.env）> `data/admin-credentials.json`
  > `seed/admin-credentials.json`；直接填写在 compose 中的密码请使用引号，若密码含 `$` 需写成 `$$`（或使用 `.env`）；
  `data/admin-credentials.json` 可放置同格式 `{username,passwordSalt,passwordHash}` 作为环境变量未设置时的覆盖）；
- 登出游戏后浏览器会回到 `/login`，输入其他用户名和密码即可切换账号，不会自动进入默认账号；
- 账号文件 `data/accounts.json`、SDK 安装映射 `data/sdk-accounts.json`、玩家数据 `data/players/<账号GUID>.json`；
- 每个账号的卡组、外观收藏、头像设置、玩家资料、排位数据均按账号 GUID 独立保存，服务器重启不丢失；
- 超级账号 `hanlu1215`：训练家等级 100 / 声望 9、对战通行证 100 级、全部货币 999,999,999、排位加成档案；
- 其他新账号：训练家等级 1 / 声望 0 / 经验 0、对战通行证 1 级、货币 0、排位 0 场 0 分（隐藏分默认 1500），
  仍赠送 6 套初始热门卡组与男女默认装扮；客户端补丁解锁全部卡牌与个性化资源；旧策略创建的非超级账号
  （如 `SYSU_LYC`）首次加载会按新账号重置一次；
- 标准赛制规则使用国服赛制标记 G / H / I / J（兼容官方 H/I/J 与基本能量 / 特例清单）；
- 活动弹窗屏蔽：新闻 `news_0.0` 清空、`gifts_0.0` 赠礼列表清空且玩家 profile 的 `gifts` 标记全部已领取；
  超级账号 `me6-expansionchallenge` 满级无弹窗，新账号从 1 级 0 经验开始；
- 好友：好友申请 / 同意 / 拒绝 / 拉黑与好友列表已接入服务器并保存到 `data/social.json`，游戏内好友列表通过 STOMP 获取；
  启用 Quaxly.Party 对局引擎（见“好友对战 / 匹配”）后好友挑战与匹配对局由该引擎实际开局。
- 卡牌库：服务器提供全部 110 个系列（`set-manifest_0.0`）的 `card-database-*` 文档，客户端加载约 17,680 行卡牌数据。
  牌组编辑器里的“卡牌库”默认按当前牌组的赛制筛选（标准赛制只显示 G/H/I/J 合法卡牌），
  点击筛选（滑杆图标）把“赛制”改为“所有”即可看到全部历史卡牌；这是官方 UI 行为，不是数据库缺卡。

## 已实现接口（摘要）

- `GET /services.json` → `{ cdn, api, account }`
- 账号：`POST /api/game/login`、`GET/POST /login`、`POST /api/game/login/poll`、`POST /api/user/token`、`GET /api/user/profile`、`DELETE /api/user/session`；
  管理员登录：`GET/POST /admin/login`、`POST /admin/logout`（成功后下发 `ptcgl_admin_session` Cookie）；
  账号管理（均需管理员登录，未登录返回 302/401）：`GET /accounts`、`POST /accounts/register`、`POST /accounts/update`、`POST /accounts/password`
- SDK：`POST /api/account/v1/external/token/{register,auth,refresh,login}` → FlatBuffers `TokenResponse`
- 路由与配置：`POST /api/user/v1/external/routing/route`、`POST /api/config/v1/external/configdocument/get` / `getMultiple`、
  `GET /cdn/rainier/GameSettings/<version>/GameSettings.json`
- 内容镜像：`GET/HEAD /cdn/<path>`（本地种子/缓存 → 官方 CDN 镜像）
- 玩家数据：`profile/get`、`profile/getAll`、`user/v1/external/data/get|overwrite|save`
- 收藏：`collections/{create,update,delete,get,list,all,batch,onlyUpdated}`
- 商城/库存：`wallet/get`、`inventory/get`、`progressions/get`、`shop/offerings/active`、`shop/offerings/batch_purchase_counts`、
  `tcgo/getStatus`、`carddex/getCardDexData`、`carddex/setCardDexViewed`
- 好友：`friend/friend-requests/all|send|accept|reject|block`、`friend/friendships/remove`、`friend/blocked`、`friend/blocked/unblock`；
  STOMP `GetAllFriendsRequest` → `GetAllFriendsResponse`、`GetFriendOnlineStatusRequest` → `FriendOnlineStatusNotification`
- 好友挑战 / 匹配协议：启用 Quaxly.Party 对局引擎时由引擎处理 STOMP `ProposeDirectMatch` / `AcceptDirectMatch` / `CancelDirectMatch`、
  `BeginMatchmaking` / `CancelMatchmaking`、`JoinGame`、对局隧道 `PlayerMessage` 与断线恢复；Node 内部提供引擎所需的
  `GET /api/game/session`、`GET /api/game/friends` 与 Console 配置连接。未启用时回退内置简易 STOMP 处理器
- 游戏服务查询：`POST /api/gameserver/v1/external/query`（超级账号 prestige 满级 / expansion challenge 满级；
  新账号等级 1 / 经验 0 / 排位 0；FTUE 跳过、任务/统计等）、`POST /api/gameserver/v1/external/service/info`
- 调试：`GET /health`、`/api/lan/info`、`/api/lan/debug/stomp`、`/api/lan/debug/capture`

## 本地运行与测试

```bash
cd server
node src/index.js          # 默认 http://<LAN-IP>:8080
PTCGL_LAN_PORT=18080 PTCGL_LAN_DISCOVERY=0 node src/index.js
node --test                # 20 项自动测试（Node 22+）
```

测试覆盖：服务目录、账号登录流程、路由、STOMP 广播、SDK token/JWT、未知 API 抓包、STOMP 二进制帧解析、
STOMP 心跳服务器时间回包、好友挑战 `SignedMatchContext` 回包与取消、账号与会话跨重启持久化、
玩家收藏/设置跨重启持久化、超级账号与新账号差异、旧非超级账号数据一次性重置、初始卡组/装扮/排位持久化、
对战卡组选择持久化、全卡牌/头像库存与旧损坏装扮修复、管理员账号管理鉴权（未登录拒绝修改、错误密码拒绝、
Cookie 登录、退出后会话失效、通过 compose/环境变量覆盖管理员用户名与密码、离线本地 GameSettings 路由、
测试卡组 AI 从 43 套强势 / 官方 60 张卡组中随机选择）。

## 后续路线

1. **排位战绩结算**：把对局上报回写 Node 玩家排位数据（当前排位读取为初始值，对局胜负暂不影响排位）；
2. **服务器端好友通知**：把 Node 好友申请实时推送到 Quaxly.Party 的连接通知；
3. **更多模式配置与观战**。

## 说明

- 本目录仅做局域网内自建服务，请使用正版游戏并仅在局域网自用。
- 第三方 Mod 与自建服可能违反游戏用户协议，风险自行评估。
- 协议分析基于本地安装的游戏程序集与 Quaxly 插件反编译，仅用于互操作性研究。
- `server/seed/game-data-base.json` 的基础对战规则 / 动作数据改编自开源项目 Omukade Cheyenne 的 `MockData/game-data.json`（AGPL-3.0），
  并针对当前客户端 MatchLogic 版本补充了 `FinishSetup` 的 StartTurn 触发目标与 `AfterEndTurn` 回合衔接动作；
  如再分发本服务端，请保留来源说明并遵循 AGPL-3.0。

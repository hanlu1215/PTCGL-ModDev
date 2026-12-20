# PTCGL 局域网私服完整部署指南（离线资源包版）

本文是从零部署**完整可离线对战的 PTCGL 局域网私服**的操作手册，适用于 NAS / Debian / 支持 Docker Compose 的 Linux 主机。
包含：部署目录准备、离线资源包解压、证书、`.env` 配置、启动、验证、客户端安装、离线/在线切换、备份回退与故障排查。

> 图片/卡牌/规则数据对应版本：Pokémon TCG Live `1.45.1.1340455` / Unity `6000.3.5f2`。
> 游戏本体更新后的适配流程见 [README.md](README.md#游戏本体更新后的兼容性与处理)。

## 1. 部署前准备

### 1.1 服务端主机要求

- 已安装 Docker Engine 与 Docker Compose v2（`docker compose version` 可用）
- 建议至少预留 **10 GB** 可用磁盘（解压资源约 4.3 GB，上传临时占用另计）
- 固定局域网地址，本文示例：`192.168.100.107`，对外/校园网地址：`172.25.5.156`
- 端口：`19240/tcp`（HTTPS/API/WebSocket）、`19241/udp`（局域网发现，可选）

### 1.2 需要放到 NAS 部署目录的文件

在 NAS 上创建部署目录（下文统一用 `/srv/ptcgl-lan-server`，按实际路径替换）：

```bash
mkdir -p /srv/ptcgl-lan-server
cd /srv/ptcgl-lan-server
```

确保以下文件位于**同一个目录**（即 `docker-compose.yml` 所在目录）：

| 文件 | 说明 |
| --- | --- |
| `docker-compose.yml` | 来自本仓库 `ptcgl-lan-server/docker-compose.yml`（必须是最新版本，含 `PTCGL_LAN_UPSTREAM_CDN` 配置） |
| `ptcgl-offline-pack-core.zip` | 离线资源包核心压缩包（约 1.3 GB） |
| `ptcgl-offline-pack-card-images.zip` | 中文卡图镜像压缩包（约 2.9 GB） |
| `certs/lan-cert.pem`、`certs/lan-key.pem` | HTTPS 证书与私钥（已有证书可直接放入 `./certs/`） |
| `.env` | 管理员凭据与离线开关（下一节创建；也可以从开发机 `ptcgl-lan-server/.env` 复制） |

离线资源包 SHA-256（可用于确认上传完整）：

```text
d68d21d3d8169a7680df551c1f64f6c8380e684b7e57be96b922f11a8ef154ac  ptcgl-offline-pack-core.zip
138ab2d87d5fc17b41aeb8f8e5a6c81c0e1add00fbdc99eb4988f3adb1a7f53b  ptcgl-offline-pack-card-images.zip
```

在 NAS 上校验（如果 `sha256sum` 可用）：

```bash
sha256sum ptcgl-offline-pack-core.zip ptcgl-offline-pack-card-images.zip
```

### 1.3 HTTPS 证书

`docker-compose.yml` 默认读取：

- `./certs/lan-cert.pem`
- `./certs/lan-key.pem`

如果已有随客户端分发的 `lan-cert.pem` / `lan-key.pem`，直接复制到 `/srv/ptcgl-lan-server/certs/` 即可。
自签名证书需要覆盖客户端使用的地址（如 `172.25.5.156` 与 `192.168.100.107` 的 IP SAN），并在每台 Windows 客户端
通过管理器“HTTPS 证书 → 安装证书（信任）”写入受信任根证书。证书生成命令见 [README.md](README.md) 的“TLS 证书”一节。

## 2. 解压离线资源包

两个 zip 的路径都是相对部署目录的，**直接在 `docker-compose.yml` 所在目录解压即可自动合并**，
不会删除已有的 `data/accounts.json`、`data/players/`、`data/social.json`、`data/admin-credentials.json` 等玩家数据。

```bash
cd /srv/ptcgl-lan-server

# 目录中没有 unzip 时先安装：sudo apt-get update && sudo apt-get install -y unzip
unzip -q -o ptcgl-offline-pack-core.zip
unzip -q -o ptcgl-offline-pack-card-images.zip
```

> 如果 NAS 没有 `unzip`，可以用 Python 解压（进入部署目录执行）：
> ```bash
> python3 -m zipfile -e ptcgl-offline-pack-core.zip .
> python3 -m zipfile -e ptcgl-offline-pack-card-images.zip .
> ```
> Windows 主机可在 PowerShell 中 `Expand-Archive -LiteralPath .\ptcgl-offline-pack-core.zip -DestinationPath . -Force`。

解压后目录应至少包含：

```text
/srv/ptcgl-lan-server/
├── docker-compose.yml
├── .env
├── certs/
│   ├── lan-cert.pem
│   └── lan-key.pem
├── data/
│   ├── accounts.json              # 已有则保留；首次启动自动创建
│   ├── players/                   # 玩家存档；已有则保留
│   ├── config-cache/              # 790 份配置文档（由 core 包提供）
│   └── content/                   # 离线 /cdn/ 资源镜像（由两个包合并）
│       ├── rainier/Content/StandaloneWindows64/1.45.1/
│       │   ├── <16 个日期分桶>/manifest_en_<分桶>
│       │   ├── <25 个本地化分桶>/en.gzip
│       │   ├── 10,494 个官方非卡牌资源包
│       │   └── 313 个官方卡牌兜底包
│       └── ptcgl-locale/windows/
│           ├── manifest.json
│           └── bundles/<31,696 个中文卡图包>
├── rainier-data/                  # card-carddefinitions + game-data
├── managed/                       # 游戏 1.45.1 的 Managed 程序集（MatchLogic.dll 等）
└── README-OFFLINE.txt             # 包内简要说明
```

### 2.1 检查解压是否成功

```bash
# 文件大小：content 约 4.1 GB，config-cache 约 49 MB，rainier-data 约 186 MB，managed 约 43 MB
du -sh data/content data/config-cache rainier-data managed

# 关键文件存在性
ls -l data/content/ptcgl-locale/windows/manifest.json
ls -l data/content/rainier/Content/StandaloneWindows64/1.45.1/10101_0000/manifest_en_10101_0000
ls -l rainier-data/game-data/Standard.json
ls -l managed/MatchLogic.dll
```

如果开发机上有仓库，也可以完整校验离线资源（需要 Node.js）：

```bash
node scripts/verify-offline-content.mjs /srv/ptcgl-lan-server/data/content
# 期望输出：Chinese card bundles: 31696 verified
#          offline content verification: ok=42545 bad=0 ...
#          OFFLINE CONTENT OK
```

> 如果出现 `data/content/data/content/...` 路径，说明解压目录多套了一层，请把内层 `data/content` 内容重新合并到
> `/srv/ptcgl-lan-server/data/content/`。确认无误后可删除两个 zip 释放空间。

## 3. 配置 `.env`

在 `/srv/ptcgl-lan-server/.env` 写入（如果文件已存在，请检查并修改对应项）：

```env
# 超级管理员（/admin/login 与 /accounts 使用）
PTCGL_LAN_ADMIN_USERNAME=admin
PTCGL_LAN_ADMIN_PASSWORD=请改成你自己的随机强密码

# 完全离线：留空 = 不访问官方 CDN，只使用本地 data/content 与种子资源
PTCGL_LAN_UPSTREAM_CDN=

# 可选：指定镜像标签（默认 latest；回退时填备份标签，见第 8 节）
# PTCGL_LAN_IMAGE_TAG=latest
```

```bash
chmod 600 /srv/ptcgl-lan-server/.env
```

说明：

- 管理员密码请使用随机强密码，建议字母 + 数字；如果密码包含 `$`，在 `.env`/compose 中需写成 `$$`。
- 管理员用户名/密码也可以通过 `docker-compose.yml` 的 `environment` 直接覆盖；环境变量优先级最高。
- `PTCGL_LAN_UPSTREAM_CDN=` 留空是**完全离线**的关键；如果以后想恢复“缺资源时从官方 CDN 拉取”的在线模式，
  删除该行或填 `https://cdn.studio-prod.pokemon.com/`。
- `docker-compose.yml` 中必须有：
  ```yaml
  PTCGL_LAN_UPSTREAM_CDN: "${PTCGL_LAN_UPSTREAM_CDN-https://cdn.studio-prod.pokemon.com/}"
  ```
  否则 `.env` 中的空值不会传入容器。可用下面命令确认：
  ```bash
  grep -n 'PTCGL_LAN_UPSTREAM_CDN' docker-compose.yml
  ```

## 4. 启动服务端

```bash
cd /srv/ptcgl-lan-server
docker compose pull
docker compose up -d --force-recreate
docker compose ps
docker compose logs -f --tail=100
```

首次启动时：

- 容器会加载 `./rainier-data` 与 `./managed`，Quaxly.Party 对局引擎会建立
  `data/party/card-index.bin` 卡牌索引（通常十几秒到一分钟）；
- 期望日志中出现：
  - `inventory built: ... items`
  - `[party] match host ready (friend battles and online matchmaking enabled)`
- 健康检查需要 1–2 分钟（`docker compose ps` 显示 `healthy` 或 `starting` 属正常）。

## 5. 验证服务端

```bash
# 健康检查
curl -sk https://127.0.0.1:19240/health

# 局域网/对外地址信息（页面也可直接浏览器打开）
curl -sk https://172.25.5.156:19240/api/lan/info
curl -sk https://172.25.5.156:19240/api/lan/debug/party
```

确认：

- `/health` 返回 `"ok": true`
- `/api/lan/info` 中 `"cardDefinitionsAvailable": true` 且 `"friendBattleAvailable": true`
- `/api/lan/debug/party` 中 `"available": true`、`managedDir: "/opt/rainier.assembly"`、`rainierDataDir: "/app/rainier-data"`

管理员页面：

- 登录地址：`https://172.25.5.156:19240/admin/login`（或 `https://192.168.100.107:19240/admin/login`）
- `/accounts` 与账号修改接口只允许管理员登录后访问，普通游戏 `/login` 不需要管理员权限。
- 管理员密码以 `.env` 中配置为准；首次启动后旧的管理员登录会话会失效。

## 6. Windows 客户端安装

推荐使用新版绿色客户端 `dist/PTCGL.Client-0.5.2.zip`（大小与 SHA-256 见 [../docs/RELEASE_NOTES.md](../docs/RELEASE_NOTES.md) 及 `.sha256` 文件）；
客户端完整使用说明（按钮、两种模式、卡图来源、测试卡组 AI、命令行、排查）见 [../docs/CLIENT_USAGE.md](../docs/CLIENT_USAGE.md)：

1. 完全关闭 `Pokemon TCG Live` 和旧的管理器窗口。
2. 解压 `PTCGL.Client-0.5.2.zip` 到任意目录（确保 `PTCGL.ClientManager.exe` 与 `payload\` 同级）。
3. 运行 `PTCGL.ClientManager.exe`。
4. 在“HTTPS 证书”区选择随包的 `payload\certs\lan-cert.cer`，点击 **安装证书（信任）**（需要同意 UAC）。
   - 如果服务端使用其他自签名证书，请选择对应 `.cer` 文件。
5. 在“模式二：汉化 + 自建私服”中：
   - 服务器地址填：`https://172.25.5.156:19240/services.json`
     （局域网直连可填 `https://192.168.100.107:19240/services.json`）；点 **保存地址**。
   - “卡图资源”选择：
     - **离线（局域网）**：使用 NAS 上的 `data/content/ptcgl-locale/windows/manifest.json` 中文卡图镜像（推荐，完全断网可用）；
     - **在线（互联网）**：使用 `https://p-locale.mivm.cn/windows/manifest.json` 在线卡图源（需要客户端电脑能访问互联网）。
   - 点 **一键安装：汉化 + 私服**。
6. 点击“启动游戏”或直接运行 `Pokemon TCG Live.exe`，浏览器会自动打开 `/login` 注册/登录页面。
   首次进入主菜单/卡组时，中文卡图会缓存到 `BepInEx\plugins\PTCGL.ChineseMod\cards-cache\`。

命令行等价操作（在客户端解压目录执行）：

```powershell
.\PTCGL.ClientManager.exe --install-private https://172.25.5.156:19240/services.json offline
# 或者在已安装后单独切换卡图来源：
.\PTCGL.ClientManager.exe --set-card-source offline
.\PTCGL.ClientManager.exe --set-card-source online
.\PTCGL.ClientManager.exe --status
```

好友电脑执行相同步骤（同一版本客户端、同一服务器地址、各自安装证书），然后到 `/login` 注册新账号，
两个账号互相加好友并接受挑战即可开局。

## 7. 完全离线验证

在确认部署完成后，断开 NAS 与 Windows 客户端的外网（关闭路由器 WAN / 断开外网但保留局域网），然后：

1. 重新创建或重启容器：
   ```bash
   cd /srv/ptcgl-lan-server
   docker compose up -d --force-recreate
   docker compose logs -f --tail=100
   ```
   日志中不应出现 `content mirror fetched` 或 `from upstream`。
2. 在客户端选择 **离线（局域网）**，重启游戏，验证：
   - 能打开 `/login` 并注册 / 登录；
   - 能进入主菜单、卡组编辑、卡牌库和库存；
   - 能进入“测试卡组”并完成基本回合；AI 每局随机使用 43 套强势 / 官方卡组之一，且客户端日志出现
     `[lan-ai] offline AI difficulty tuning installed`（v0.5.1 增强生效）；
   - 两个账号能互加好友、发起挑战、接受并进入对局；
   - `BepInEx\LogOutput.log` 中出现 `Chinese card image loaded`，不出现连接 `p-locale.mivm.cn` 失败后卡住的情况。
3. 服务端 `/api/lan/info` 仍返回 `cardDefinitionsAvailable: true`、`friendBattleAvailable: true`。

如果离线时卡图缺失：检查客户端 `BepInEx\config\ptcgl.zh-cn.mod.cfg` 的 `[CardImages]` 是否指向
`https://172.25.5.156:19240/cdn/ptcgl-locale/windows/manifest.json`，并确认服务端
`data/content/ptcgl-locale/windows/bundles/` 有 31,696 个文件。

## 8. 在线资源 / 离线资源切换

- **客户端中文卡图来源**：管理器“卡图资源”单选或 `--set-card-source offline|online`；切换后重启游戏。
- **服务端缺失资源回退官方 CDN**：编辑 `.env`：
  - 完全离线：`PTCGL_LAN_UPSTREAM_CDN=`
  - 允许在线补齐：删除该行，或改成 `PTCGL_LAN_UPSTREAM_CDN=https://cdn.studio-prod.pokemon.com/`
  - 修改后执行 `docker compose up -d --force-recreate`。
- 两种模式可同时使用：离线包里的资源始终优先；在线开关只决定“本地没有的资源是否向官方 CDN 请求”。

## 9. 备份、更新与回退

### 9.1 升级前备份

```bash
cd /srv/ptcgl-lan-server
tar czf ../ptcgl-backup-$(date +%Y%m%d).tar.gz \
  .env docker-compose.yml data rainier-data managed

docker tag ghcr.io/hanlu1215/ptcgl-lan-server:latest \
  ghcr.io/hanlu1215/ptcgl-lan-server:backup-$(date +%Y%m%d)
```

`data/` 包含账号、玩家卡组/存档、管理员凭据（如自行创建过 `data/admin-credentials.json`）等，请妥善保管。

### 9.2 更新服务端镜像

```bash
cd /srv/ptcgl-lan-server
docker compose pull
docker compose up -d --force-recreate
docker compose logs -f --tail=100
```

`./data` 持久化卷会保留账号与玩家数据；`./rainier-data`、`./managed`、`./data/config-cache` 不会被覆盖，
按新版本需要更新对应资源包。

### 9.3 回退到旧镜像

```bash
# 在 .env 中设置（日期换成实际备份标签）
# PTCGL_LAN_IMAGE_TAG=backup-20261220
docker compose up -d --force-recreate
# 注意：回退时不要执行 docker compose pull，避免覆盖本地 backup 标签
```

## 10. 常见问题排查

| 现象 | 排查与处理 |
| --- | --- |
| `docker compose pull` 失败 | 检查 NAS 到 `ghcr.io` 的网络/代理；也可以先从开发机 `docker save` 镜像后 `docker load` |
| 容器一直 `unhealthy` 或 `/health` 无法访问 | `docker compose logs --tail=200`；确认 TLS 证书/私钥存在且可读；确认 19240 端口没有被占用 |
| 浏览器打开 HTTPS 报证书错误 | 客户端电脑执行管理器“安装证书（信任）”；确认证书 SAN 包含当前访问 IP/域名 |
| `/api/lan/info` 的 `friendBattleAvailable` 为 `false` | 检查 `data/content` 之外是否还缺少 `./managed/MatchLogic.dll` 与 `./rainier-data`；看日志是否有 `[party] match host skipped`；首次启动等待索引完成 |
| 卡在主菜单“正在加载” | 看服务端日志里 404 的 `/cdn/` 路径；核对两个离线 zip 是否都已解压到正确层级；核对 `data/config-cache` 与 `data/content` 路径（不要多套一层目录） |
| 离线能登录但卡面缺失/卡住 | 客户端“卡图资源”选“离线（局域网）”；检查 `ptcgl.zh-cn.mod.cfg` 中 `CardImageManifestUrl=https://<服务器>:19240/cdn/ptcgl-locale/windows/manifest.json`；确认 `data/content/ptcgl-locale/windows/manifest.json` 存在 |
| `/accounts` 自动跳转登录页 | 正常行为：未登录管理员会跳转 `/admin/login`；使用 `.env` 中 `PTCGL_LAN_ADMIN_USERNAME/PASSWORD` 登录 |
| 上传/解压时磁盘不足 | 解压前预留至少 10 GB；可以在确认服务正常后删除两个 zip 和临时目录 |
| 修改 `.env` 后不生效 | 需要 `docker compose up -d --force-recreate` 重建容器；确认 `docker-compose.yml` 中已透传 `PTCGL_LAN_UPSTREAM_CDN` |
| 旧客户端 `0.4.0` 没有卡图资源单选 | 换用 `dist/PTCGL.Client-0.5.2.zip`，或用命令行 `PTCGL.ClientManager.exe --set-card-source offline`，或手动编辑 `ptcgl.zh-cn.mod.cfg` |
| 测试卡组 AI 总是同一套卡组或明显偏弱 | 更新服务端镜像到最新 `latest` 并执行 `docker compose up -d --force-recreate`（服务端日志应出现 `AI deck pool built: 43 strong decks`）；确认客户端为 `0.5.1` 及以上且 `LogOutput.log` 有 `[lan-ai] offline AI difficulty tuning installed` |
| 基本能量被提示超过 4 张 | 换用 `dist/PTCGL.Client-0.5.2.zip`（修复 G 标基本能量误计入 4 张限制规则） |

更多服务端接口、账号规则、好友/对战说明与游戏更新处理见 [README.md](README.md)；
客户端使用说明见 [../docs/CLIENT_USAGE.md](../docs/CLIENT_USAGE.md)，发行清单与校验值见 [../docs/RELEASE_NOTES.md](../docs/RELEASE_NOTES.md)。

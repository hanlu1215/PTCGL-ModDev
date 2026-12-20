# PTCGL 客户端管理器使用说明（v0.5.2）

本文面向使用发布包 `PTCGL.Client-0.5.2.zip` 的玩家，说明如何安装、切换模式、选择卡图来源、使用离线 AI 测试卡组、使用命令行，以及如何卸载和排查问题。

- 适用游戏：Pokémon TCG Live Windows 版 `1.45.1.1340455`（Unity `6000.3.5f2`）
- 适用系统：Windows 10 / 11 x64，无需安装 .NET SDK（管理器使用系统自带 .NET Framework 4.x）
- 管理器不会修改 `Pokemon TCG Live.exe` 或任何原始游戏文件，所有改动都位于游戏目录的 `BepInEx` 与插件子目录，可随时卸载恢复。

> 完整服务端从零部署（Docker、离线资源包解压、HTTPS 证书、`.env`、备份回退）请看 [DEPLOY.md](../ptcgl-lan-server/DEPLOY.md)。
> 版本变更与发布清单请看 [CHANGELOG.md](../CHANGELOG.md) 与 [RELEASE_NOTES.md](RELEASE_NOTES.md)。

## 1. 解压与目录结构

将 `PTCGL.Client-0.5.2.zip` **完整解压**到任意目录（不要只复制 exe，`payload\` 必须与 exe 同级）：

```text
PTCGL.Client-0.5.2/
├── PTCGL.ClientManager.exe      # 图形界面 + 命令行
├── 启动客户端管理器.cmd          # 双击启动图形界面
├── 用户指引.txt                  # 精简操作指引（压缩包内唯一的用户文档）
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

客户端压缩包只包含运行所需文件、精简《用户指引.txt》和许可文件；本文、README、INSTALL、CHANGELOG、发行说明等开发文档仅保留在代码仓库中。

管理器是绿色便携程序：设置、备份、卡图缓存都保存在 exe 同目录（`settings.ini`、`backups\`），不写注册表。

## 2. 首次使用

1. 完全关闭 `Pokemon TCG Live` 以及旧的管理器窗口。
2. 双击 `启动客户端管理器.cmd` 或 `PTCGL.ClientManager.exe`。
3. 管理器会自动定位游戏目录；若未找到，点状态区的 **选择目录** 手动指定 `Pokemon TCG Live.exe` 所在目录。
4. 根据需求选择下面两种模式之一并点击对应的 **一键安装**。

安装、卸载、切换模式、保存服务器地址或证书前请先关闭游戏；游戏运行期间管理器会拒绝修改。

## 3. 模式一：仅汉化 + 代理（官方服务器）

适用于继续连接官方服务器、只希望使用简体中文汉化的情况。

1. 在“模式一：仅汉化 + 代理”中填写：
   - **代理地址**：默认预填 `http://127.0.0.1:7890`，按本机代理软件实际端口修改；留空表示不使用代理。
   - **绕过直连**：默认预填 `cdn.studio-prod.pokemon.com`，多个域名用逗号分隔。
2. 点击 **一键安装：汉化 + 代理**：
   - 安装 / 更新 BepInEx 与 `PTCGL.ChineseMod`；
   - 将代理设置写入 `<游戏目录>\BepInEx\config\ptcgl.zh-cn.mod.cfg`；
   - 自动移除私服桥接 `LanBridge`，避免误连私服；
   - 卡图来源自动使用在线中文卡图源，与官方模式一致。
3. 点击 **启动游戏**，或直接运行 `Pokemon TCG Live.exe`。
4. 只修改代理而不重装时，可点 **仅保存代理设置**。
5. 不再使用汉化时点模式一的 **一键卸载**，会移除汉化插件与配置；若没有其他 BepInEx 插件，同时移除管理器安装的 BepInEx。

代理只作用于游戏进程，不修改 Windows 系统代理，也不改变游戏网络协议。

## 4. 模式二：汉化 + 自建私服（Docker 服务端）

适用于连接局域网 / 自建 Docker 私服，支持完全离线运行。

### 4.1 填写服务器地址

在“模式二：汉化 + 自建私服”中填写服务器地址，例如：

- 局域网 HTTP：`http://192.168.100.107:19240/services.json`
- 局域网 / 外网 HTTPS：`https://172.25.5.156:19240/services.json`
- 本地测试：`http://127.0.0.1:18080/services.json`

也支持只输入 `http://host:port` 或登录页地址，管理器会自动规范为 `.../services.json`。
填写后点击 **保存地址**，地址会保存到 exe 同目录的 `settings.ini`，并同步写入
`<游戏目录>\BepInEx\config\ptcgl.lan.bridge.cfg`（重启游戏生效）。界面还提供 **默认服务器**、**检测连接** 与 **打开注册 / 登录页**。

### 4.2 安装 / 卸载私服模式

点击 **一键安装：汉化 + 私服**：

- 安装 / 更新 BepInEx、`PTCGL.ChineseMod` 与 `LanBridge`；
- 写入服务器地址并关闭代理，避免局域网流量绕行代理；
- 写入当前选择的卡图资源地址。

点击模式二的 **一键卸载** 会移除私服桥接、汉化插件与配置；若没有其他 BepInEx 插件，同时移除管理器安装的 BepInEx。

### 4.3 HTTPS 证书（使用自签证书时）

如果服务端使用自签名 HTTPS 证书：

1. 关闭游戏。
2. 在管理器的“HTTPS 证书”区点击 **选择证书**，选择发布包中的 `payload\certs\lan-cert.cer`，或服务端实际使用的 `.cer` / `.crt` / `.pem` 证书。
3. 点击 **安装证书（信任）**，在 UAC 提示中确认；管理器会将其安装到当前用户的“受信任根证书颁发机构”。
4. 不再需要时可在同一区域点击 **卸载证书（信任）**。

> 证书必须覆盖客户端访问的地址（IP SAN / 域名）。使用 HTTP 局域网地址时不需要安装证书。

### 4.4 卡图资源：离线（局域网）/ 在线（互联网）

模式二下方提供“卡图资源”单选，点击即保存并写入 `ptcgl.zh-cn.mod.cfg` 的 `[CardImages]`，**重启游戏后生效**：

| 选项 | 写入的 `CardImageManifestUrl` | 适用场景 |
| --- | --- | --- |
| **离线（局域网）** | `<服务器地址>/cdn/ptcgl-locale/windows/manifest.json` | 服务端已部署离线资源包，局域网 / 完全断网环境（推荐） |
| **在线（互联网）** | `https://p-locale.mivm.cn/windows/manifest.json` | 客户端可访问互联网，从公共中文卡图源下载 |

离线模式依赖服务端 `data/content/ptcgl-locale/windows/manifest.json` 与 `bundles/` 中文卡图包。
卡图首次加载后会缓存到 `<游戏目录>\BepInEx\plugins\PTCGL.ChineseMod\cards-cache\`。
服务端本身是否访问官方 CDN 由服务端 `.env` 的 `PTCGL_LAN_UPSTREAM_CDN` 控制，详见 [DEPLOY.md](../ptcgl-lan-server/DEPLOY.md)。

### 4.5 注册 / 登录与游戏

1. 确认服务端已启动且浏览器能打开 `https://<服务器>:19240/health`（或对应 HTTP 地址）。
2. 启动游戏后会打开私服 `/login` 页面；首次请注册并登录，之后使用同一账号。
3. 账号规则由服务端决定：超级管理员账号拥有满级满资源；普通注册账号从新账号开始并获赠初始卡组与装扮。
4. 好友对战 / 匹配需要服务端挂载 `rainier-data` 与 `managed`；仅单人“测试卡组”不依赖其他玩家。

### 4.6 测试卡组 AI 与难度增强（v0.5.1 起）

在私服中进入“测试卡组”进行单机对战时：

- **AI 卡组随机化**：服务端每次收到测试卡组 AI 配置请求时，会从 **43 套当前版本强势 / 官方 AI 卡组**中随机选择一套：
  - 14 套官方 AI 卡组（`ai-decks_0.0`，含 Dragapult ex、Mega Charizard X、Mega Lucario 等）；
  - 6 套当前对战卡组（`me-battle-decks_0.0`）；
  - 20 套当前对战通行证 / 赛事卡组（`bp-decks_0.0` 中的 ME1–ME6、Mew ex、Sylveon ex、Mega Rayquaza、Mega Malamar、Zekrom ex、Reshiram ex、WCS Jellicent ex 等）；
  - 3 套经典 SV 卡组（Gardevoir ex、Charizard ex、Dragapult ex）。
  所有卡组均校验为 60 张；每次新开测试卡组对局都会重新随机，玩家不会整局面对同一套固定卡组。
- **AI 出牌难度增强**：客户端 `LanBridge` 对游戏内置 `OfflineAI` 做了防御式增强（不替换游戏规则引擎）：
  - 手牌优先级排序：优先使用搜索 / 抽卡 / 能量加速类物品与支援者，把 Boss's Orders 等高价值翻盘卡留到后面；
  - 攻击选择：遍历所有合法招式，按实际伤害 / 招式威力与能量消耗评分，优先打出最高收益的合法攻击；
  - 首发选择：优先放置高 HP、可进化的基础宝可梦，而不是简单取手牌第一张；
  - 每回合操作上限由 10 次提高到 28 次，让 AI 能更充分地展开后再攻击。
- **兼容与回退**：上述增强由 Harmony 补丁实现，每个补丁都带异常保护；若游戏版本变化导致目标方法不存在或补丁失败，会自动回退到游戏原始 AI 行为，不影响对局启动。日志中会输出
  `[lan-ai] offline AI difficulty tuning installed ...` 或回退警告。
- 说明：离线 AI 仍基于游戏内置简化逻辑，不会达到人类或天梯对手强度；如遇卡组池配置缺失，服务端回退到保底卡组并记录日志。

## 5. 命令行（可选）

在客户端解压目录打开 PowerShell / CMD：

```powershell
# 查看状态（当前模式、组件、服务器地址、卡图来源）
.\PTCGL.ClientManager.exe --status

# 模式一：安装 / 卸载汉化 + 代理
.\PTCGL.ClientManager.exe --install-localization http://127.0.0.1:7890 cdn.studio-prod.pokemon.com
.\PTCGL.ClientManager.exe --uninstall-localization

# 模式二：安装私服（可同时指定卡图来源）
.\PTCGL.ClientManager.exe --install-private https://192.168.100.107:19240/services.json offline
.\PTCGL.ClientManager.exe --install-private https://192.168.100.107:19240/services.json online
.\PTCGL.ClientManager.exe --uninstall-private

# 仅修改配置
.\PTCGL.ClientManager.exe --set-server https://192.168.100.107:19240/services.json
.\PTCGL.ClientManager.exe --set-card-source offline
.\PTCGL.ClientManager.exe --set-card-source online
.\PTCGL.ClientManager.exe --set-proxy http://127.0.0.1:7890 cdn.studio-prod.pokemon.com

# 证书与恢复
.\PTCGL.ClientManager.exe --install-cert
.\PTCGL.ClientManager.exe --uninstall-cert
.\PTCGL.ClientManager.exe --restore-official
.\PTCGL.ClientManager.exe --launch
```

旧别名 `--install` / `--uninstall` 等价于模式一的安装 / 卸载；`--help` 显示完整用法。
`--install-private` 未指定卡图来源时使用当前已保存的设置（默认离线）。

## 6. 配置文件与日志

| 路径 | 作用 |
| --- | --- |
| `<客户端目录>\settings.ini` | 管理器设置：游戏目录、代理、私服地址、卡图来源等（绿色保存） |
| `<客户端目录>\backups\` | 安装 / 更新插件前的备份 |
| `<游戏目录>\BepInEx\config\ptcgl.zh-cn.mod.cfg` | 汉化插件配置：`[Network]` 代理、`[CardImages]` 卡图开关与清单地址 |
| `<游戏目录>\BepInEx\config\ptcgl.lan.bridge.cfg` | 私服桥接配置：服务器地址、局域网 HTTP 放行等 |
| `<游戏目录>\BepInEx\LogOutput.log` | 游戏与全部插件的运行日志（排查问题首选） |
| `<游戏目录>\BepInEx\plugins\PTCGL.ChineseMod\cards-cache\` | 已下载的中文卡图缓存 |

`ptcgl.zh-cn.mod.cfg` 关键项示例：

```ini
[Network]
ProxyUrl = http://127.0.0.1:7890
NoProxy = cdn.studio-prod.pokemon.com

[CardImages]
EnableCardImageLocalization = true
CardImageManifestUrl = https://p-locale.mivm.cn/windows/manifest.json
```

## 7. 升级、卸载与恢复官方原版

- **升级客户端**：关闭游戏，将新版本压缩包解压到新目录；可把旧目录的 `settings.ini` 复制到新目录后重新点一次对应模式的“一键安装”，无需手动清理。
- **切换模式**：直接点击另一种模式的“一键安装”，管理器会自动移除冲突组件。
- **彻底恢复官方原版**：关闭游戏，点击管理器底部 **彻底恢复官方原版**（或 `--restore-official`）。它会删除游戏目录下的 `winhttp.dll`、`winhttp.dll.disabled`、`doorstop_config.ini`、`.doorstop_version`、`BepInEx` 文件夹与 `preloader_*.log`，不会删除游戏本体文件。
- **手动临时停用**：将游戏根目录 `winhttp.dll` 重命名为 `winhttp.dll.disabled` 即可跳过 BepInEx 直接启动官方模式；恢复时改回原名。
- **只停用私服、保留汉化**：将 `<游戏目录>\BepInEx\plugins\LanBridge` 重命名为 `LanBridge.disabled`。
- **游戏本体更新后**：本客户端针对 `1.45.1.1340455` 适配，官方更新后可能失效；更新前请备份游戏目录与 `settings.ini`，兼容性处理和恢复步骤见
  [ptcgl-lan-server/README.md](../ptcgl-lan-server/README.md#游戏本体更新后的兼容性与处理)。

## 8. 常见问题

| 现象 | 处理 |
| --- | --- |
| 提示找不到 payload / 无法安装 | 确认整个压缩包已解压，`payload\` 与 `PTCGL.ClientManager.exe` 位于同一目录，不要只复制 exe |
| 提示游戏正在运行 | 完全退出 `Pokemon TCG Live`（包括托盘/后台进程）后重试 |
| 打开私服页面提示证书不受信任 / `NET::ERR_CERT_*` | 使用管理器“安装证书（信任）”安装与服务端匹配的证书；确认证书 SAN 包含当前访问的 IP / 域名；使用 HTTP 地址则无需证书 |
| 登录后卡在主菜单加载或卡图空白 | 模式二选择“离线（局域网）”并重启游戏（需服务端已解压离线资源包）；或切换“在线（互联网）”；检查 `LogOutput.log` 中卡图请求是否 404 |
| 加载卡在 52/61 并报 10099 | 确认服务端为最新镜像（本地 `GameSettings.json` 的 `contentpath` 已指向 `/cdn/rainier/Content/StandaloneWindows64/1.45.1/`）；检查 NAS 上离线资源包是否解压到正确层级 |
| 连不上私服 / 一直转圈 | 管理器点“检测连接”或浏览器访问 `/health`；确认客户端与服务端在同一局域网、代理已关闭；HTTPS 地址与证书一致 |
| 测试卡组 AI 仍然很弱 | 确认已安装 v0.5.1 及以上客户端并在 `LogOutput.log` 中看到 `[lan-ai] offline AI difficulty tuning installed`；更新服务端镜像后 AI 卡组才会从固定卡组变为 43 套随机强势卡组 |
| 基本能量被提示超过 4 张 | 该问题已在 v0.5.2 修复（G 标基本能量不再计入“同名卡最多 4 张”规则）；请换用最新客户端 |
| 日志出现 `Font gate: no usable Chinese font` | 中文字体包加载失败，汉化整体停用；重新安装客户端并确认 `payload\plugins\PTCGL.ChineseMod\translations\zh-CN\fonts\quaxly-localization-fonts.bundle` 存在 |
| 回到官方后活动 / 公告 / 规则缓存异常 | 先备份，再删除 `%USERPROFILE%\AppData\LocalLow\pokemon\Pokemon TCG Live\config-cache` 与 `config-cache-local`，让官方重新下载 |

更多故障排查与服务端维护见 [DEPLOY.md](../ptcgl-lan-server/DEPLOY.md) 与 [ptcgl-lan-server/README.md](../ptcgl-lan-server/README.md)。

## 9. 免责声明与许可

- 本项目为非官方第三方 Mod 与自建局域网服务，可能违反游戏用户协议；账号风险请自行评估，请支持正版游戏。
- 本项目源码与翻译数据采用 GPL-3.0 许可；第三方组件（BepInEx、Quaxly、OFL 字体等）许可见
  `licenses\` 与 `THIRD-PARTY-NOTICES.md`。

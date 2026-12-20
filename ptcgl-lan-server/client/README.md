# LAN 客户端接入（Windows）

本目录保留私服客户端所需的 BepInEx 插件源码：`PTCGL.LanBridge`（局域网/私服桥接）与 `build-lanbridge.ps1`。
面向用户的客户端已统一为**一个绿色压缩包**：

```text
dist/PTCGL.Client-<版本>.zip
└── PTCGL.Client-0.5.2/
    ├── PTCGL.ClientManager.exe       # 客户端管理器（图形界面 + 命令行）
    ├── 启动客户端管理器.cmd
    ├── payload/
    │   ├── bepinex/                   # BepInEx 5.4.23.6
    │   └── plugins/
    │       ├── PTCGL.ChineseMod/      # 简体中文汉化插件（界面 / 卡牌 / 字体 / 卡图）
    │       └── LanBridge/             # 私服桥接（PTCGL.LanBridge + Quaxly PartyConnector 运行时）
    └── docs / licenses / README 等
```

解压到任意目录即可使用，不需要安装运行库；设置、备份都保存在 exe 同目录，不写注册表（绿色便携）。

## 客户端管理器的两种功能

管理器会自动寻找 `Pokemon TCG Live` 游戏目录，也可以点“选择目录”手动指定。
每次安装 / 卸载 / 切换前请先关闭游戏。

### 模式一：仅汉化 + 代理

- 功能：安装 BepInEx + 简体中文汉化插件，并把代理地址写入 `BepInEx/config/ptcgl.zh-cn.mod.cfg`；
  游戏仍连接**官方服务器**，只是界面与卡牌显示为简体中文，并可选用本地 HTTP 代理。
- 一键安装：在“模式一：汉化 + 代理”中填写代理地址与绕过域名（首次打开默认已预填），点 **一键安装：汉化 + 代理**。
  如果之前装过私服桥接，会自动移除桥接组件，避免误连私服。
- 一键卸载：点 **一键卸载**，移除汉化插件与配置；如果没有其他 BepInEx 插件，同时移除由本管理器安装的 BepInEx，恢复官方原版。
- 代理地址可留空（表示关闭代理）；多个绕过域名用逗号分隔。也可点“仅保存代理设置”单独保存。
- 安装后直接启动 `Pokemon TCG Live.exe`，或在管理器点“启动游戏”。

### 模式二：汉化 + 自建私服

- 功能：安装 BepInEx + 汉化插件 + 私服桥接 `LanBridge`，并把服务器地址写入
  `BepInEx/config/ptcgl.lan.bridge.cfg`；游戏连接自己搭建的 Docker 服务端。
- 服务器地址：在“模式二”输入框填写并点击 **保存地址**。地址保存在 exe 同目录的 `settings.ini`（绿色），
  支持输入 `http://host:port`、`http://host:port/services.json` 或登录页地址，管理器会自动规范为 `.../services.json`。
  - 默认服务器：`http://192.168.100.107:19240/services.json`
  - 局域网私服：`http://192.168.100.107:19240/services.json`（LanBridge 已对私有网段放行 HTTP；如使用公网或域名请配置 HTTPS/WSS）
  - 界面提供“默认服务器”“检测连接”“打开注册 / 登录页”。
- 一键安装：点 **一键安装：汉化 + 私服**。安装时会关闭代理（避免局域网流量经过代理），并写入当前保存的服务器地址。
- 一键卸载：点 **一键卸载**，移除私服桥接、汉化插件与配置；如果没有其他 BepInEx 插件，同时移除管理器安装的 BepInEx，恢复官方原版。
- 启动 Docker 服务端后，点“启动游戏”或直接启动 `Pokemon TCG Live.exe`。浏览器会打开账号页面（`/login`），
  首次请“注册并登录”，之后用同一账号登录。
- 切换服务器：关闭游戏后在管理器修改地址并“保存地址”，或重新点一次“一键安装：汉化 + 私服”。

### 彻底恢复官方原版

管理器底部提供 **彻底恢复官方原版**：关闭游戏后删除游戏根目录下的 `winhttp.dll`、`winhttp.dll.disabled`、
`doorstop_config.ini`、`.doorstop_version`、`BepInEx` 文件夹和 `preloader_*.log`（不会删除游戏本体文件）。
如果回到官方后活动 / 公告 / 规则缓存异常，可先备份再删除
`%USERPROFILE%\AppData\LocalLow\pokemon\Pokemon TCG Live\config-cache` 与 `config-cache-local` 后重启游戏。

## 命令行

```powershell
.\PTCGL.ClientManager.exe --status
.\PTCGL.ClientManager.exe --install-localization [代理地址] [绕过域名]   # 模式一：一键安装
.\PTCGL.ClientManager.exe --uninstall-localization                     # 模式一：一键卸载
.\PTCGL.ClientManager.exe --install-private https://192.168.1.10:8443/services.json  # 模式二：一键安装
.\PTCGL.ClientManager.exe --uninstall-private                          # 模式二：一键卸载
.\PTCGL.ClientManager.exe --set-proxy http://127.0.0.1:7890 cdn.studio-prod.pokemon.com
.\PTCGL.ClientManager.exe --set-server https://192.168.1.10:8443/services.json
.\PTCGL.ClientManager.exe --restore-official
.\PTCGL.ClientManager.exe --launch
```

旧别名 `--install` / `--uninstall` 仍可用，分别等价于模式一的安装 / 卸载。

## 构建

```powershell
# 1) 汉化插件 + 统一客户端管理器（仓库根目录）
powershell -File scripts\build.ps1

# 2) 桥接插件（需要本机游戏 Managed 程序集）
powershell -File ptcgl-lan-server\client\build-lanbridge.ps1

# 3) 打包唯一的客户端 zip（dist\PTCGL.Client-<版本>.zip）
powershell -File scripts\package-release.ps1 -SkipBuild

# 或一步构建并打包：
powershell -File scripts\package-release.ps1
```

## LanBridge 做了什么

- 应用 `AssemblyName.Create` 修复以兼容含非 ASCII 字符（`Pokémon`）的安装路径；
- 为 BepInEx 自带 HarmonyX 2.9 提供字符串类型名解析；
- 加载 `Quaxly.PatchRuntime.dll` / `Quaxly.PartyConnector.Core.dll`，重定向 Community SDK 到 `Lan.ServicesUrl`，
  并以自定义 transpiler 等价实现 `PlatformSetupPatch.AuthCallPatch`（绑定 PartyAccountSession）；
- 为 STOMP 心跳补服务器时间响应，初始化 `ClientTimeProvider`；
- 在标准赛制规则中补充国服 G 标卡牌（`RulesFormat.BuildValidationData` postfix：合法卡牌、4 张上限、卡组数量、基础宝可梦、ACE SPEC 规则集）；
- “测试卡组”支持：绕过无效卡组校验，拦截 `CardInfoQueries.GetCardDataAsync` 并按本机卡牌数据库为离线对局生成 MatchLogic `CardSource`，
  使用服务端提供的基础 `game-data-base.json` 让本地离线 AI 对局可以启动、出招与切换回合。
  已补充常见物品 / 支援者卡基础效果（高级球、友好宝芬、宝可平板、夜间担架、反击捕捉器、老大的指令、奇树、莉莉艾的决心、Hilda 等）；
  当前限制：攻击仅做简化伤害结算，特性 / 宝可梦道具 / 特殊状态 / 部分训练家卡效果尚未完整实现。
- v0.5.1 起 `OfflineAiTuning` 通过 Harmony 增强内置 `OfflineAI`：每回合操作上限 10 → 28、优先搜索 / 抽卡训练家、
  优先最高伤害合法招式、优先高 HP / 可进化基础宝可梦首发；全部补丁带异常保护，不兼容当前游戏版本时自动回退原始 AI。
  完整的客户端使用说明见 [../../docs/CLIENT_USAGE.md](../../docs/CLIENT_USAGE.md)。

配置项（`BepInEx/config/ptcgl.lan.bridge.cfg`）：

```ini
[Lan]
ServicesUrl = http://192.168.100.107:19240/services.json
PartyId = lan
GameVersion =
```

> 客户端 LanBridge 已对 loopback 与私有网段（10/8、172.16/12、192.168/16 等）放行 HTTP，局域网自玩可直接使用 HTTP；公网地址仍要求 HTTPS/WSS。
> 汉化卡图默认从 `https://p-locale.mivm.cn/windows/manifest.json` 拉取，可在 `ptcgl.zh-cn.mod.cfg` 中
> 修改 `CardImageManifestUrl` 或关闭 `EnableCardImageLocalization`；界面与卡牌文字不依赖外网。

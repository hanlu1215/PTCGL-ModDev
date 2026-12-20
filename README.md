# PTCGL 简体中文汉化 Mod（PTCGL-ModDev）

面向 **Pokémon TCG Live Windows 版（Unity 6000.3.5f2 / Mono，游戏 1.45.1.1340455）** 的非官方简体中文汉化插件。
不修改 `Pokemon TCG Live.exe` 与任何原始游戏文件；BepInEx 插件、翻译数据、字体包全部位于游戏目录下独立的
`BepInEx/plugins/PTCGL.ChineseMod/` 中，可一键卸载。

> 当前版本：**v0.5.2**（2026-12-20 构建）。已完成：界面 / 启动页 / 卡牌文本汉化、中文字体与字体门控、可选代理、
> **统一绿色客户端管理器 `PTCGL.ClientManager.exe`（两种模式：仅汉化 + 代理 / 汉化 + 自建私服，均可一键安装 / 一键卸载）**、
> **中文卡图（卡面图片）离线 / 在线双来源切换**、**局域网 Docker 私服（含离线资源包，可完全断网对战）**、
> **测试卡组 AI 随机使用 43 套当前版本强势 / 官方卡组，并由客户端增强出牌难度**。
> v0.5.2 修复了国服 G 标基本能量被误计入“同名卡最多 4 张”规则的问题（基本能量不限数量），并将客户端发布包精简为
> 仅含运行文件、精简《用户指引》与许可文件。
> 尚未实现：完整 Updater 差异报告、文本溢出微调；招式名与部分效果文本仍缺译，缺译内容保留英文。

## 功能概览

| 功能 | 说明 |
| --- | --- |
| 界面文本汉化 | 通过 `LocalizationManager.ReplaceLocTable` Postfix 将译文覆写进游戏自身文本表（仅 `en` 语言、仅覆盖表内已有键、格式记号不一致时保留英文）。主菜单、卡组、设置、加载页等实测为中文 |
| 启动页汉化 | `StartupLocalization.GetString` Postfix：加载进度、错误弹窗、重试按钮等 47 条内置启动文本 + `ui.json` 译文，优先使用 `ui.json`，缺键回退内置译文 |
| 首次启动语言选择 | `LanguageSelect.Initialize` Postfix 将写死在预制体里的 `English` 按钮改为 `简体中文`；`settings_en` 强制显示为简体中文，不修改实际语言代码（游戏仍以 `en` 运行，不向服务器发送新语言代码） |
| 中文字体 | 加载随插件分发的 TMP 字体包（Noto Sans CJK SC Regular/Medium/Bold），挂入 `TMP_Settings.fallbackFontAssets` 与各 Akkó 字重资产的 fallback 表；字体不可用时**不应用任何文本汉化**（字体门控），避免方框/空白 |
| 卡牌数据库文本 | Postfix `BytesCardDataTableProvider.GetCardDataTable`，按稳定 `archetypeID` 在内存中改写 `DataTable`：`LocalizedCardName`（卡名显示与排序）、`EN Attack Name[N]`、`EN Attack Text[N]`、`extraSearchText`、`evolvesInto`；`EN Card Name` 保留英文以保证规则判定；`union_function` 等受保护值不改写 |
| 卡牌卡图（卡面图片） | Postfix/Prefix `AssetBundleManager.DownloadOrLoadFromCacheBundle`：对 `en` 卡图资源包（`<系列>_en_<编号>[_t]`）从 Quaxly 兼容清单服务器（默认 `https://p-locale.mivm.cn/windows/manifest.json`，可改为自建/NAS 地址）下载对应中文卡图包，校验哈希后缓存到插件目录 `cards-cache/` 并交给游戏加载；清单不可达、包不存在、哈希不符或加载失败时回退游戏原始英文卡图加载流程。配置项：`[CardImages] EnableCardImageLocalization`（默认 `true`）、`CardImageManifestUrl` |
| 英文回退 | 缺译键/缺译卡牌字段一律保留游戏英文原文；不做机器翻译补全、不编造规则文本 |
| 未翻译导出 | 文本表覆写时把表内缺译键导出到 `untranslated/ui_untranslated.json`，记号不一致键导出到 `untranslated/ui_token_mismatch.json`，供后续更新词典 |
| 代理配置（可选） | `BepInEx/config/ptcgl.zh-cn.mod.cfg` 的 `[Network] ProxyUrl / NoProxy`。仅对游戏进程：设置标准代理环境变量（`HTTP_PROXY/HTTPS_PROXY/ALL_PROXY/NO_PROXY` 及小写）与 Unity 的 `UNITY_PROXYSERVER/UNITY_NOPROXY`；Patch `HttpWebRequest.GetServicePoint` 使 `.NET` 请求使用实例代理；Patch Mono `WebSocketHandle.ConnectSocketAsync` 让 WebSocket 走 HTTP CONNECT 隧道；代理模式下把启动连通性探针超时从 5s 放宽到 15s（探针逻辑不变，仍发真实请求）。不修改系统代理，不改变游戏网络协议；默认关闭 |
| 版本记录 | 启动时记录游戏/Unity/插件/词典版本到 `state/version-state.json`，游戏版本变化时输出警告日志 |
| 私服与测试卡组 AI | 模式二连接局域网 Docker 私服；测试卡组每局随机从 43 套当前强势 / 官方卡组中选取 AI 卡组，`LanBridge` 增强 AI 出牌顺序、首发、招式选择与每回合操作次数 |

## 目录结构

```text
PTCGL-ModDev/
├── src/
│   ├── PTCGL.Core/          # 数据模型、TranslationStore、记号校验、未翻译收集、代理配置、非 ASCII 路径修复
│   ├── PTCGL.Localization/  # 文本表覆写、启动页/语言选择补丁、字体加载与 fallback 安装
│   ├── PTCGL.CardDatabase/  # 卡牌 DataTable 改写、富文本后缀修正与中文卡图资源包替换
│   ├── PTCGL.Updater/       # 版本记录（完整差异报告待后续阶段）
│   ├── PTCGL.Plugin/        # BepInEx 入口 Plugin.cs
│   └── Directory.Build.props
├── translations/zh-CN/
│   ├── ui.json              # 界面 locId → 中文（6555 条）
│   ├── cards.json           # archetypeID → 字段译文（10366 个 archetype）
│   ├── cards_supplement.json # 卡名补译源（211 条，由 merge_card_supplement.mjs 合并入 cards.json）
│   ├── dictionary.json      # 物种名术语表（1959 条，供翻译参考）
│   ├── manifest.json        # 词典元数据与来源
│   └── fonts/               # TMP 中文字体包 + OFL 许可
├── tools-extract/           # 开发期 Node 原型脚本（卡表解码、词典生成、缺口提取、补充词典合并、代理诊断）
├── tools/PTCGL.ModManager/  # WinForms 统一客户端管理器源码（编译为 PTCGL.ClientManager.exe）
├── docs/用户指引.txt        # 客户端压缩包内附的精简用户指引
├── docs/CLIENT_USAGE.md     # 客户端管理器完整说明（仓库文档，不打入客户端压缩包）
├── docs/RELEASE_NOTES.md    # 发行说明与产物校验值（仓库文档，不打入客户端压缩包）
├── scripts/
│   ├── build.ps1            # Roslyn csc 构建插件与管理器（无需 .NET SDK）
│   ├── build-manager.ps1    # 单独编译 WinForms 管理器
│   ├── package-release.ps1  # 打包唯一的绿色客户端 dist/PTCGL.Client-<版本>.zip（管理器 + payload）
│   ├── install.ps1 / uninstall.ps1
│   ├── Check-GameVersion.ps1 / Snapshot-GameFiles.ps1
│   └── Test-Launch.ps1 / Test-Retry.ps1 / Test-MainMenu.ps1
├── build/out/plugins/PTCGL.ChineseMod/  # 构建产物（可直接复制到 BepInEx/plugins）
├── build/untranslated/cards_worklist.json  # 未翻译卡牌字段工作清单（7,421 条唯一文本）
├── licenses/                # Apache-2.0（Quaxly 代码许可）
├── reports/                 # 环境、旧项目、Quaxly 方案、构建与测试报告，游戏文件基线清单
├── reference/               # 旧项目源码/数据、游戏程序集反编译、Quaxly 仓库（分析用，不参与构建）
├── LICENSE                  # GPL-3.0
└── THIRD-PARTY-NOTICES.md
```

## 统一客户端管理器（两种模式，均可一键安装 / 卸载）

客户端只分发一个绿色压缩包 `dist/PTCGL.Client-0.5.2.zip`（解压即用，不写注册表，设置与备份都在 exe 同目录）。
压缩包只包含运行所需文件、精简《用户指引.txt》和许可文件，不包含开发文档。
双击解压目录中的 `PTCGL.ClientManager.exe`（或 `启动客户端管理器.cmd`）打开管理器：

- **状态区**：游戏目录、游戏进程、已安装组件（BepInEx / 汉化 / 私服桥接）、当前模式、已保存代理与服务器地址；可“选择目录”手动指定游戏。
- **模式一：仅汉化 + 代理（官方服务器）**
  - 填写代理地址与绕过直连（首次运行默认预填 `http://127.0.0.1:7890` 与 `cdn.studio-prod.pokemon.com`），点 **一键安装：汉化 + 代理**：
    安装 / 更新 BepInEx 与汉化插件，写入代理配置，自动移除私服桥接组件；
  - 点 **一键卸载**：移除汉化插件与配置，若没有其他 BepInEx 插件则同时移除管理器安装的 BepInEx，恢复官方原版；
  - “仅保存代理设置”可只保存代理而不重装。
- **模式二：汉化 + 自建私服（Docker 服务端）**
  - 在服务器地址填入默认的 `http://192.168.100.107:19240/services.json`或 `https://<NAS-IP>:8443/services.json`（NAS），
    点 **保存地址**（保存到 exe 同目录 `settings.ini`，并写入 `BepInEx/config/ptcgl.lan.bridge.cfg`）；
  - 点 **一键安装：汉化 + 私服**：安装 / 更新 BepInEx、汉化插件、`LanBridge` 私服桥接，写入服务器地址并关闭代理；
  - **卡图资源切换**（模式二下方）：`离线（局域网）` 使用私服镜像
    `<服务器地址>/cdn/ptcgl-locale/windows/manifest.json`（配合离线资源包可完全断网）；
    `在线（互联网）` 使用 `https://p-locale.mivm.cn/windows/manifest.json` 公共卡图源。点击单选即保存并写入
    `BepInEx/config/ptcgl.zh-cn.mod.cfg`，重启游戏后生效；命令行可用 `--set-card-source offline|online`
    或 `--install-private <url> [offline|online]`。服务端是否访问官方 CDN 由 NAS 的
    `PTCGL_LAN_UPSTREAM_CDN` 控制；
  - 点 **一键卸载**：移除私服桥接、汉化插件与配置，若没有其他 BepInEx 插件则同时移除管理器安装的 BepInEx；
  - 支持“默认服务器”“检测连接”“打开注册 / 登录页”。
- **操作区**：启动游戏、打开 BepInEx 日志、刷新状态、彻底恢复官方原版（清理全部 BepInEx 文件与插件，不删游戏本体）。
- 命令行：`PTCGL.ClientManager.exe --status | --install-localization | --uninstall-localization | --install-private <url> [offline|online] | --uninstall-private | --set-proxy <url> <noProxy> | --set-server <url> | --set-card-source <offline|online> | --restore-official | --launch`。
  旧别名 `--install` / `--uninstall` 等价于模式一。

配套服务端在 [ptcgl-lan-server/](ptcgl-lan-server/README.md)：一个 Docker 镜像
`ghcr.io/hanlu1215/ptcgl-lan-server:latest`，根目录提供 [ptcgl-lan-server/docker-compose.yml](ptcgl-lan-server/docker-compose.yml)，
`docker compose up -d` 即可部署；客户端模式二安装后填写该服务端地址即可注册 / 登录。
完整从零部署（含离线资源包解压与客户端设置）见
[ptcgl-lan-server/DEPLOY.md](ptcgl-lan-server/DEPLOY.md)；客户端各按钮、两种模式、卡图来源、测试卡组 AI 与
命令行说明见 [docs/CLIENT_USAGE.md](docs/CLIENT_USAGE.md)。

**测试卡组 AI（v0.5.1）**：服务端每次创建测试卡组 AI 对局时，从 43 套强势 / 官方 60 张卡组中随机选取一套
（14 套官方 AI 卡组 + 6 套当前对战卡组 + 20 套 ME1–ME6 / WCS 对战通行证卡组 + 3 套经典 SV 卡组）；
客户端 `LanBridge` 增强内置 `OfflineAI`：优化手牌使用顺序与首发宝可梦、优先选择最高伤害合法招式、每回合操作上限从 10 提高到 28。
补丁全部带异常保护，不适合当前版本时自动回退原始 AI。

> **游戏本体更新注意**：私服对战、汉化插件与 `LanBridge` 按当前 Live 版本
> `1.45.1.1340455` / Unity `6000.3.5f2` 适配，官方更新后不保证自动兼容。更新前的备份、
> 兼容性判断和处理步骤见
> [ptcgl-lan-server/README.md · 游戏本体更新后的兼容性与处理](ptcgl-lan-server/README.md#游戏本体更新后的兼容性与处理)。

## 快速开始

前置：Windows 10/11 x64、已安装 Pokémon TCG Live（默认位于
`%USERPROFILE%\The Pokémon Company International\Pokémon Trading Card Game Live`）。

```powershell
# 1. 构建（自动查找 VS 2022 的 Roslyn csc 与游戏 Managed 目录）
powershell -ExecutionPolicy Bypass -File scripts\build.ps1

# 2. 安装（首次会安装 BepInEx 5.4.23.6 到游戏目录，不改动任何原始文件）
powershell -ExecutionPolicy Bypass -File scripts\install.ps1

# 3. 启动游戏；日志：<游戏目录>\BepInEx\LogOutput.log
```

需要代理时编辑 `<游戏目录>\BepInEx\config\ptcgl.zh-cn.mod.cfg`（重启游戏生效）：

```ini
[Network]
ProxyUrl = http://127.0.0.1:7890
# 可选：以下域名不走代理（例如 CDN 直连更稳定）
NoProxy = cdn.studio-prod.pokemon.com

[CardImages]
# 中文卡图（卡面图片）替换开关与清单地址（可改为 NAS/自建服务器上的同格式 manifest.json）
EnableCardImageLocalization = true
CardImageManifestUrl = https://p-locale.mivm.cn/windows/manifest.json
```

卸载：`powershell -ExecutionPolicy Bypass -File scripts\uninstall.ps1`（自动移除插件与由本 Mod 安装的 BepInEx）。

### 发布给其他用户（唯一绿色客户端压缩包）

```powershell
powershell -ExecutionPolicy Bypass -File scripts\package-release.ps1
```

生成 `dist\PTCGL.Client-<版本>\` 与 `dist\PTCGL.Client-<版本>.zip`（含 `.sha256`），当前为 `dist\PTCGL.Client-0.5.2.zip`：

```text
PTCGL.Client-0.5.2/
├── PTCGL.ClientManager.exe     # 无需 .NET SDK；Win10/11 自带 .NET Framework 4.x
├── 启动客户端管理器.cmd
├── 用户指引.txt                # 精简操作指引（仅此用户文档）
├── payload/
│   ├── bepinex/                # BepInEx 5.4.23.6
│   ├── certs/                  # 随包 HTTPS 测试证书（如有）
│   └── plugins/
│       ├── PTCGL.ChineseMod/   # 汉化插件（DLL、译文、中文字体包）
│       └── LanBridge/          # 私服桥接（PTCGL.LanBridge + Quaxly PartyConnector 运行时）
├── LICENSE
├── THIRD-PARTY-NOTICES.md
└── licenses/
```

开发文档（README / INSTALL / CHANGELOG / CLIENT_USAGE / RELEASE_NOTES）保留在仓库中，不再打入客户端压缩包。

便携模式下管理器从 exe 同目录的 `payload\` 读取插件与 BepInEx，设置保存在同目录 `settings.ini`，
重装备份保存在同目录 `backups\`；开发目录模式仍沿用 `build\out`、`.tools\bepinex` 与 `build\manager\settings.ini`。
用户侧无需运行任何构建脚本，解压一个压缩包即可使用两种模式的一键安装 / 卸载。

服务端交付为单个 Docker 镜像与 compose 文件（`ptcgl-lan-server/docker-compose.yml`），详见
[ptcgl-lan-server/README.md](ptcgl-lan-server/README.md)。

更多细节：

- 客户端使用说明（模式 / 卡图 / AI / 命令行 / 排查）：[docs/CLIENT_USAGE.md](docs/CLIENT_USAGE.md)
- 服务端完整部署指南：[ptcgl-lan-server/DEPLOY.md](ptcgl-lan-server/DEPLOY.md)
- 发行说明与校验值：[docs/RELEASE_NOTES.md](docs/RELEASE_NOTES.md)
- 安装/配置/常见问题：[INSTALL.md](INSTALL.md)
- 版本变更：[CHANGELOG.md](CHANGELOG.md)
- 环境检测：[reports/environment_report.md](reports/environment_report.md)
- 旧项目分析：[reports/legacy_project_analysis.md](reports/legacy_project_analysis.md)
- Quaxly 方案分析：[reports/quaxly_reference_analysis.md](reports/quaxly_reference_analysis.md)
- 构建报告：[reports/build_report.md](reports/build_report.md)
- 测试报告：[reports/test_report.md](reports/test_report.md)

## 翻译数据与已知限制

- **界面文本**：6,555 条（来自 GPL-3.0 旧项目 Hill-98/ptcg-live-zh-mod，经当前 1.45.1 文本表校验后 6,502 条应用成功、
  44 条因格式记号不一致保留英文、9 条旧键不在当前表；当前文本表 10,725 键中其余 4,178 键未翻译，已导出待译）。
- **卡牌文本**：按 `archetypeID` 索引 10,366 个卡牌原型；实测主菜单加载的 81 张卡表中 16,121 行 / 65,975 个字段写入译文，
  104 个字段因记号不一致保留英文，24 个受保护值跳过。旧数据 + 2026-12-17 补译后**卡名已 100% 覆盖**（211 条缺失卡名由
  `translations/zh-CN/cards_supplement.json` 补全并合并）；招式名仍缺 3,956 条唯一文本、招式/卡牌效果仍缺 3,465 条唯一文本
  （`build/untranslated/cards_worklist.json` 可逐条填写 `zh` 后用 `tools-extract/merge_card_supplement.mjs` 合并）。
  新增人类角色名（Jacinthe、Gwynn、Aarune、Naveen、Tarragon、Philippe、Canari、Jett、Grisham、Urbain 等）暂无官方简中名，采用暂定音译。
- **卡牌图片（卡面）**：卡面是服务器下发的卡图资源包（位图）。本 Mod 默认从 Quaxly 兼容清单服务器拉取中文卡图资源包替换英文包
  （实测 `me1_en_076` 等卡图包可下载、校验并加载，含 7 个资源；清单含 31,932 个卡图包），缓存于插件目录 `cards-cache/`；
  清单中尚无对应中文包（如更新但未收录的新系列）或网络失败时自动回退英文卡图。可通过 `CardImageManifestUrl` 指向 NAS/自建镜像。
  卡牌名称/招式/效果在列表、详情、对局文本覆盖等由数据库文本驱动的位置同样显示中文。
- **硬编码/服务端文本**：不经过 `LocalizationManager` / `StartupLocalization` 的硬编码英文、服务端下发原文、卡图烘焙文字不翻译。
- **离线/登录前弹窗**：远程文本表加载失败（未登录/无网络）时，依赖 `ReplaceLocTable` 的部分预登录弹窗文本保持英文。
- **新卡/新文本**：游戏更新后新增的 key / 新卡默认英文回退；请使用 `untranslated/` 导出文件与后续工具更新词典。
- **条款风险**：使用第三方 Mod 可能违反游戏用户协议，请自行评估；本项目不修改对战逻辑、服务器交互或网络协议。

## 许可

- 本项目源码与翻译数据：GPL-3.0（见 `LICENSE`）。
- 翻译数据来源：Hill-98/ptcg-live-zh-mod（GPL-3.0）。
- 部分实现移植自 Quaxly.Localization / Quaxly.DesktopHost（Apache-2.0，见 `licenses/Apache-2.0.txt`）。
- 中文字体：Noto Sans CJK SC（SIL OFL 1.1）。
- 详见 `THIRD-PARTY-NOTICES.md`。

# PTCGL 简体中文汉化 Mod（PTCGL-ModDev）

面向 **Pokémon TCG Live Windows 版（Unity 6000.3.5f2 / Mono，游戏 1.45.1.1340455）** 的非官方简体中文汉化插件。
不修改 `Pokemon TCG Live.exe` 与任何原始游戏文件；BepInEx 插件、翻译数据、字体包全部位于游戏目录下独立的
`BepInEx/plugins/PTCGL.ChineseMod/` 中，可一键卸载。

> 当前版本：**v0.3.1**（2026-12-17 构建）。已完成：环境/旧项目/Quaxly 方案分析、BepInEx 5 插件框架、界面文本汉化、
> 启动页/语言选择汉化、中文字体加载与字体门控、卡牌数据库文本汉化、可选游戏进程代理配置、未翻译文本/记号不一致导出、
> **图形化管理器 `PTCGL.ModManager.exe`（一键切换汉化/原版、重新安装、卸载、代理设置）**、**全部 211 条缺失卡名补译**、
> **卡牌卡图（卡面图片）中文化（从 Quaxly 兼容清单服务器下载中文卡图资源包替换英文卡图，失败自动回退英文）**。
> 尚未实现：完整 Updater 差异报告、C# 版 ExtractText/CompareDatabase/ValidateTranslation 工具、文本溢出微调；
> 招式名（缺 3,956 条唯一文本）与招式/卡牌效果文本（缺 3,465 条唯一文本）待分批翻译。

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
├── tools/PTCGL.ModManager/  # WinForms 图形化管理器源码（编译为根目录 PTCGL.ModManager.exe）
├── docs/使用说明.txt        # 发布包用户快速上手说明（随压缩包分发）
├── scripts/
│   ├── build.ps1            # Roslyn csc 构建插件与管理器（无需 .NET SDK）
│   ├── build-manager.ps1    # 单独编译 WinForms 管理器
│   ├── package-release.ps1  # 打包便携发布包 dist/PTCGL.ModManager-<版本>.zip（payload + 管理器）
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

## 图形化管理器（切换汉化 / 原版 / 重装 / 卸载）

双击项目根目录的 `启动汉化管理器.cmd`（或 `PTCGL.ModManager.exe`）打开窗口：

- 状态区：游戏目录、游戏进程、BepInEx、汉化插件、词典版本、当前汉化状态（汉化已启用 / 汉化已关闭（原版模式）/ 未安装（原版））。
- 按钮：
  - **开启汉化 / 启用**：缺少 BepInEx 或插件时自动从项目内资源安装，移除 `disabled` 标记，写入启用配置；
  - **关闭汉化（原版）**：在插件目录写入 `disabled` 标记并关闭配置开关（此时插件不加载译文、不设置代理、不打任何补丁，游戏按原版运行；文件保留，可随时重新开启）；
  - **重新安装汉化**：用 `build\out` 中最新构建产物覆盖安装并启用；
  - **仅卸载汉化插件**：删除插件目录（保留 BepInEx）；
  - **完整卸载（含 BepInEx）**：删除插件目录及由本工具安装的 BepInEx 文件，恢复原版游戏目录；
  - **保存代理设置**：编辑并保存 `ProxyUrl` / `NoProxy`（重启游戏后生效；管理器首次运行会自动继承现有配置中的代理设置）。
- 支持命令行（便于脚本/自动化）：`PTCGL.ModManager.exe --status | --enable | --disable | --reinstall | --uninstall-plugin | --uninstall-all | --set-proxy <url> <noProxy>`。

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

### 发布给其他用户（便携发布包）

```powershell
powershell -ExecutionPolicy Bypass -File scripts\package-release.ps1
```

生成 `dist\PTCGL.ModManager-<版本>\` 与 `dist\PTCGL.ModManager-<版本>.zip`（含 `.sha256`）。压缩包为方案 A 便携布局：

```text
PTCGL.ModManager-0.3.1/
├── PTCGL.ModManager.exe        # 无需 .NET SDK；Win10/11 自带 .NET Framework 4.x
├── 启动汉化管理器.cmd
├── payload/plugin/             # 游戏插件（DLL、译文、中文字体包）
├── payload/bepinex/            # BepInEx 5.4.23.6（winhttp.dll、doorstop、BepInEx）
├── docs/使用说明.txt           # 解压即用的中文说明
└── README/INSTALL/CHANGELOG/LICENSE/licenses/THIRD-PARTY-NOTICES
```

便携模式下管理器从 exe 同目录的 `payload\` 读取插件与 BepInEx，设置保存在
`%APPDATA%\PTCGL.ModManager\settings.ini`，重装备份保存在 `%LOCALAPPDATA%\PTCGL.ModManager\backups\`；
开发目录模式仍沿用 `build\out`、`.tools\bepinex` 与 `build\manager\settings.ini`。用户侧无需运行任何构建脚本。

更多细节：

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

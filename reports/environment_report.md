# 第一阶段：环境检测报告

- 检测日期：2026-12-16（UTC+8 约 19:44 – 20:12）
- 检测主机：Windows 11 Pro 10.0.26300，x64
- 工作目录：`D:\PTCGL-ModDev`
- 原始游戏文件指纹基线：`reports/game_manifest_before_install.json`（482 个文件，含 SHA-256）
- 机器可读检测结果：`reports/environment_check.json`（`scripts/Check-GameVersion.ps1` 输出）

## 1. 游戏定位与版本

| 项目 | 结果 |
| --- | --- |
| 安装目录 | `C:\Users\hanlu\The Pokémon Company International\Pokémon Trading Card Game Live` |
| 主程序 | `Pokemon TCG Live.exe`（678,040 字节，2026-12-03 19:55） |
| 附加目录 | `Updater\1.5.0\Updater.exe`（2026-03-31）、`D3D12\D3D12Core.dll`、`MonoBleedingEdge\`、`Pokemon TCG Live_BurstDebugInformation_DoNotShip\` |
| 注册表卸载项 | 无 PTCGL 卸载项（MSI 安装为每用户安装，位于用户目录，非 Program Files） |
| 游戏数据目录 | `Pokemon TCG Live_Data\` |
| 游戏内版本号 | `1.45.1.1340455`（来自 `Player.log` 中 `TelemetryManager` 的 `applicationVersion`） |
| Unity 版本 | **6000.3.5f2**（`3fa8bc678cb0`）；exe/UnityPlayer.dll 的 FileVersion 为 `6000.3.5.4171964` |
| 安装源 | `C:\Users\hanlu\Downloads\PokemonTCGLiveInstaller.msi`（197 MB，2026-12-08 下载；`E:\Download\` 有同名副本） |

定位方式：开始菜单/桌面快捷方式 `Pokémon TCG Live.lnk` → 目标路径；目录名含非 ASCII 字符 `é`，
PowerShell 脚本通过通配符 `The Pok*mon Company International\Pok*mon Trading Card Game Live` 发现目录，
避免 PowerShell 5.1 脚本编码问题。

## 2. 运行时类型检测：Mono（非 IL2CPP）

| 检查项 | 结果 |
| --- | --- |
| `Pokemon TCG Live_Data\Managed\` | **存在**，共 217 个托管程序集（`Assembly-CSharp.dll`、`Assembly-CSharp-firstpass.dll`、`TPCILocalization.dll` 等） |
| `Pokemon TCG Live_Data\il2cpp_data\` | 不存在 |
| `GameAssembly.dll` | 不存在 |
| `global-metadata.dat` | 不存在 |
| `MonoBleedingEdge\EmbedRuntime\` | 存在 `mono-2.0-bdwgc.dll`、`MonoPosixHelper.dll`（Mono 运行时） |
| `UnityPlayer.dll` | 35,773,864 字节，版本 6000.3.5.4171964 |
| 结论 | **Unity 6000.3.5f2 + Mono 后端**，应采用 BepInEx 5（Mono / Doorstop）方案，不需要 IL2CPP 插件方案 |

补充检查：

- `*_Data/Plugins/x86_64/`：`fmodstudio.dll`、`lib_burst_generated.dll`、`resonanceaudio.dll`。
- `*_Data/StreamingAssets/`：仅 FMOD `.bank` 音频与 `google-services-desktop.json`，无文本资源。
- `*_Data/Resources/`：`unity default resources`、`unity_builtin_extra`；同级有 `resources.assets`（6.1 MB）及各 `sharedassets*.assets`。
- 无加密/加壳迹象；托管程序集可用 ILSpy 正常反编译，资源与配置缓存为明文 JSON / Base64 二进制表。

## 3. 关键程序集与本地化/卡牌系统初步分析

217 个托管程序集中的关键程序集：

- `TPCILocalization.dll`（38,912 B）：`TPCI.Localization.LocalizationManager`、`LocalizationData`、`LocText`、`LocalizationSettings`、`LocalizationFontMap` 等。
- `TPCI.Localization.Api.dll` / `TPCI.Localization.Impl.dll`：`DynamicStringTemplates`、`DynamicStringProvider`（卡牌效果/动态 UI 模板，`[token]` 占位符，内部通过 `IStaticStringProvider.TryGetString` 取文本）。
- `TPCILocalizationAPI.dll`：接口定义（`ILocalizationManager` 等）。
- `TPCI.RainierClient.dll`（6.2 MB）：主客户端，含全局命名空间 `StartupLocalization`、`LocalizationBootstrapper`、`CardDatabaseManager`、`_Rainier.Scripts.Localization.*`。
- `CardDatabase.DataAccess.dll`（151,552 B）：`CardDataRow`、`CardDataTable`、`CardActionDataRow`、`CardDataRowRichTextTransformer`、`BytesCardDataTableProvider`、`DataTableCustomFormatter` 等。
- `SharedLogicUtils.dll`：`SharedLogicUtils.source.CardData.ConfigCardDataTablesProvider`。
- `TPCIAssetBundleSystem.dll`：`AssetBundleManager`、`AssetBundleObject`（内部实现较旧版变化较大）。
- `Unity.TextMeshPro.dll`（446,464 B）：TMP 2.x 运行时，含 `TMP_FontAsset.CreateFontAsset(string fontFilePath, ...)`。
- `Newtonsoft.Json.dll`、`System.Data.dll`（游戏自带，可与插件共享）。

### 3.1 UI 本地化机制（当前版本 1.45.1）

- `LocalizationManager.TryGetString(string resourceID, out string value, bool outputDebugLog = false)`：
  - 先将 `resourceID` 转为小写，再查 `_loadedLocTable.locTable`（回退表 `_fallbackLocTable`）。
  - `GetString(resourceID)` 内部调用 `TryGetString`。
- `LocText`（MonoBehaviour）通过 `LocalizationManager.GetString / SetTextByIDFormat` 推送文本到
  `TMP_Text` 或 `UnityEngine.UI.Text`；`LocalizationManager.Awake()` 还会通过反射给
  `TMP_Text.localizationManager` 赋值，使 TMP 内建本地化也走同一管理器。
- 文本表来源：`LocalizationConfigManager` → `GZipLocalizationTableProvider` 读取
  `localization-bundle-manifest_0.0`，将多个远端目录的 `{locale}.gzip` 解压缓存到
  `%USERPROFILE%\AppData\LocalLow\pokemon\Pokemon TCG Live\localization-cache\<目录>\<locale>`。
  本机缓存 `en` 共 36 个目录（`20260801_1700` … `20261215_1900`），合并后 **10,725 个 key**。
- `StartupLocalization`（`TPCI.RainierClient.dll`，全局命名空间）：启动/语言选择界面自己的
  `List<LocValue> locValues`（字段 `locID, en, fr, it, de, es, esla, ptbr`），方法
  `GetString(string locID, string localePassed = "")`。
- 旧项目用到的 `TPCI.Build.GameVersionInfo` / `TPCI.Build` 命名空间现已位于
  `TPCIBuildtoolsRuntime.dll`（`TPCI.Build.GameVersionInfo` 存在）。

### 3.2 卡牌数据来源与结构（当前版本）

- 卡牌数据库来自用户缓存目录
  `%USERPROFILE%\AppData\LocalLow\pokemon\Pokemon TCG Live\config-cache\card-database-*_en_0.0.json`：
  - 共 **165 个** `card-database-*_en_0.0.json` 文件（覆盖 bw1 … me6、sv、swsh、xy 等系列），另有
    `card-databases-manifest_0.0.json`、`actionsTable_0.0.json`、`rarity-manifest` 等配置。
  - 文件结构：`{"id","revision","keys":{"table":{"contentBinary":"<base64>"}}}`。
  - `contentBinary` 解码后为 `CardDatabase.DataAccess.DataTableCustomFormatter` 格式：表名（如 `ME6_EN`）、
    列定义（64 列）与行数据（值前 1 字节标志：0=值、1=DBNull、2=null）。
  - 全部 165 张表合计 **39,438 行**，**25,849 个唯一 cardID**（少量 cardID 在多份表文件重复，内容一致）。
  - 主要列：`cardID`、`EN Card Name`、`LocalizedCardName`、`EN Type`、`EN Attack Name` / `EN Attack Name 2..4`、
    `EN Attack Text` / `EN Attack Text 2..4`、`EN Cost` / `EN Cost 2..4`、`Damage` / `Damage 2..4`、
    `EN Weakness Type`、`Weakness Amount`、`EN Resistance Type`、`Resistance Amount`、`EN Evolves From`、
    `HP`、`Retreat`、`category`、`archetypeID`、`longFormID`、`extraSearchText`、`setCode`、`seriesCode` 等。
  - `category` 枚举：`0=None, 1=Pokemon, 2=Trainer, 3=Energy`。
- `CardDatabaseManager.Initialize()` 使用 `ConfigCardDataTablesProvider(..., LocalizationManager.Instance.localizationSettings.GetSubstitutionLanguageTag("cards"), ...)`，
  当前语言 `en` → 加载 `*_en_*` 缓存。
- `CardDataRow` 构造时读取 `DataRow`；`LocalizedCardName` 取自 `LocalizedCardName` 列（当前内容等于英文名）；
  招式名称/效果经 `GetLocalizedActionName(actionIndex, languageCode)` / `GetLocalizedActionText(...)` 读取
  `EN Attack Name*` / `EN Attack Text*` 列；`CardActionDataRow`（战斗日志/提示）同样从其父卡行读取。
- 富文本：`CardDataRowRichTextTransformer` 将 `{G}` 等能量标记、`ex`/`V`/`VMAX`/`GX` 等后缀转换为
  `<sprite name="...">`；其 `ReplaceExLowerInCardNameWithSpriteTag(string, ICardFormatFlags)` 与
  `ReplaceVInCardNameWithSpriteTag(string)` 仍存在，但仅识别带空格的英文后缀（`" ex"` / `" V"`）。
- `extraSearchText` 列可用于扩展中文搜索词，并可作为“已本地化”标记载体。
- 结论：可在内存中拦截 `CardDataRow` 构造函数，按稳定 `cardID` 覆写 DataRow 的
  `LocalizedCardName`、`EN Attack Name*`、`EN Attack Text*` 单元格并追加 `extraSearchText`，
  不改动缓存文件、不影响对战逻辑与网络协议。

### 3.3 字体系统

- 游戏 UI 使用 TextMeshPro（`Unity.TextMeshPro.dll`）。`LocalizationManager.LoadFonts` 从
  `fontsOptions.fontBundleNamesForFontIDs` 与资源路径 `Fonts/fallback/fallback` 加载 TMP 字体资源。
- 未在游戏 `Managed`/`StreamingAssets` 中发现现成中文字体；下载缓存位于
  `AppData\LocalLow\Unity\pokemon_Pokemon TCG Live\`（1,743 个条目，卡图与资源包）与 LocalLow 缓存。
- 本机**未安装 Unity Editor/Unity Hub**，无法用编辑器重新打包 TMP Font Asset；但当前
  `Unity.TextMeshPro.dll` 暴露 `TMP_FontAsset.CreateFontAsset(string fontFilePath, int faceIndex,
  int samplingPointSize, int atlasPadding, GlyphRenderMode renderMode, int atlasWidth, int atlasHeight)`，
  可在运行时直接从字体文件创建动态 SDF 字体资源，第六阶段据此实现字体回退。
- 旧项目字体为老版本 Unity 打包的 `TextMeshPro_font.windows`（15.9 MB），**不能假定兼容 Unity 6000.3**，
  需在本阶段之后实测或改用上述运行时方案。

### 3.4 构建工具链环境

| 工具 | 状态 |
| --- | --- |
| .NET SDK | **未安装**（`dotnet --list-sdks` 为空；仅 .NET 6.0.16 / 8.0.21 运行时） |
| Roslyn 编译器 | 可用：`VS 2022 Community\MSBuild\Current\Bin\Roslyn\csc.exe`（4.14.0） |
| MSBuild | 可用：`VS 2022 Community\MSBuild\Current\Bin\MSBuild.exe`（但不带 .NET SDK 目标） |
| netstandard2.1 引用程序集 | 从 NuGet `NETStandard.Library.Ref 2.1.0` 获取到 `.tools\netstandard-ref\` |
| Node.js | v24.21.0（用于开发期只读分析脚本） |
| Python | 不可用（WindowsApps 存根，`python -c` 退出码 49） |
| Git | 2.55.0.windows.2 |
| 网络 | GitHub git/codeload 限速约 50 KB/s；raw.githubusercontent.com 与 NuGet 正常；.NET SDK 直连下载极慢，故放弃安装 SDK，改用 VS Roslyn csc 直接编译 |

实际采用的构建方式：`scripts/build.ps1` 调用 VS Roslyn `csc.exe`，
引用 netstandard2.1 引用程序集、BepInEx 5.4.23.6 `core/`、游戏 `Managed/` 中的
`Newtonsoft.Json.dll`、`UnityEngine.dll`、`UnityEngine.CoreModule.dll` 进行编译（详见 `reports/build_report.md`）。
同时保留了 SDK 风格 `.csproj` 文件供安装有 .NET SDK/VS 的开发者使用。

## 4. BepInEx 与既有第三方软件

- 安装前游戏目录中**没有** `BepInEx\`、`winhttp.dll`、`doorstop_config.ini`。
- 已从 GitHub Release 下载 **BepInEx 5.4.23.6**（`BepInEx_win_x64_5.4.23.6.zip`，含 Doorstop 4.6.0）
  至 `.tools\bepinex\`，并在确认 Mono 环境后由 `scripts/install.ps1` 安装到游戏目录。
- **发现既有第三方工具 Quaxly TCG 1.2.0**（`%LOCALAPPDATA%\Programs\QuaxlyTCG`，Electron 应用）：
  - 其 `Quaxly.DesktopHost` 通过在游戏进程内安装 Mono CodeBase icall 补丁来加载插件
    （`Quaxly.Localization`、`Quaxly.LoginXC`、`Quaxly.NetProxy`、`Quaxly.PartyConnector`、`Quaxly.Tweaks`）。
  - `Quaxly.NetProxy` 日志显示其把网络转发到 `laridae.mivm.cn`，`PartyConnector` 重定向 WebSocket 到
    `party-1.mivm.cn/connect`；这些属于网络层修改，**本项目不采用、不依赖，也不对其做任何评价或改动**。
  - LocalLow 下存在 `Quaxly.Localization\cards.json`、`ui.json`（机器翻译/AI 来源，许可不明），
    **本项目不复制其数据**。
  - 兼容性提示：BepInEx 与 Quaxly DesktopHost 是两套不同的注入宿主，同时运行可能相互干扰；
    测试本 Mod 时应直接启动 `Pokemon TCG Live.exe`，不要经由 Quaxly 启动器。

## 5. 数据可用性与旧翻译覆盖度（检测阶段结论）

- 游戏当前英文文本表：10,725 个 key（LocalLow `localization-cache` 合并）。
- 旧项目 `text_zh-CN/all.json + startup.json`：6,555 条译文；其中 **6,542 个 key 仍存在于当前文本表**
  （覆盖率 **61.0%**）。
- 与旧项目 `text_untranslated/all.json`（8,072 条英文快照）对比：
  - 当前 10,725 个 key 中 8,063 个在旧快照中，**2,662 个为新 key（旧项目之后新增）**；
  - 82 个 key 的英文原文发生修改（例如 `setup_place_basic`、`startup_tcgomigrate_info`、
    `special_condition_poisoned` 等），需在后续阶段复核中文译文。
- 卡牌数据库覆盖度（按旧项目 MD5 词典匹配当前 165 张表）：
  - 卡名：行命中 38,514 / 39,438（97.7%），唯一英文卡名 3,189 / 3,400（93.8%）。
  - 招式名：出现次数命中 43,285 / 59,490（72.8%），唯一英文招式名 2,997 / 6,953（43.1%）。
  - 招式效果文本：出现次数命中 33,721 / 48,791（69.1%），唯一英文文本 2,717 / 6,204（43.8%）。
  - 未命中的主要是 `me1`–`me6` 等旧项目之后的新系列，以及部分旧系列缺失翻译的招式。
- 结论：可立即复用旧项目的中文文本作为初版词典（GPL-3.0 合规使用），未翻译内容回退英文并由插件记录导出。

## 6. 运行状态与受阻事项

- 检测期间（19:49:57 起）**游戏进程 `Pokemon TCG Live.exe`（PID 38528）一直在运行**，
  且 `Player.log` 在 20:05 仍有更新；为避免干扰用户会话，没有结束该进程。
- BepInEx 5.4.23.6 与最小插件已安装到游戏目录（未改动任何原始游戏文件），但**带插件的实机启动验证
  需要先正常关闭游戏**后再执行（见 `reports/test_report.md`）。
- 非 ASCII 安装路径（`Pokémon`）：旧项目曾用 `AssemblyName.Create(fillCodebase=false)` 补丁修复
  非 ANSI 路径问题；当前 BepInEx 5 在 Unity 6 Mono 与该路径下的实际表现需在启动测试中确认。

## 7. 补充检测（20:15 之后）

- **Quaxly 开源仓库**：`https://git.192168066.xyz/Quaxly`（Forgejo）包含 `Quaxly.Localization`（汉化模组，Apache-2.0）、
  `Quaxly.DesktopHost`（插件宿主，Apache-2.0，含 BepInEx 宿主工程）、`Quaxly.PatchRuntime` 等仓库；其中 `docs/` 记录了
  当前 1.45.x 的本地化/字体/卡牌补丁证据。已克隆到 `reference/quaxly/` 并在 v0.2.0 采纳其架构。
- **本地代理**：`127.0.0.1:7890` 由 `verge-mihomo`（Clash Verge 内核）监听；直连与经代理访问各游戏域名的实测结果：
  - `www.google.com/generate_204`：直连失败、代理 204；
  - `cdn.studio-prod.pokemon.com`：直连 403（约 1 秒）、经 7890 代理 5 秒超时；
  - `access.pokemon.com` 302、`me.pokemon.com` 404、`www.pokemon.com` 200、`api.us-east-1.studio-prod.pokemon.com` 403（直连与代理均可达）；
  - 从游戏 `Player.log` / 代理日志确认游戏启动阶段访问：`www.gstatic.com`、`www.google.com`、`www.pokemon.com`、
    `cdn.studio-prod.pokemon.com`、`access.pokemon.com`、`me.pokemon.com`。
- **游戏运行验证**：直接启动（清除 shell 继承的代理环境变量）等待约 200 秒可完整加载到 `MainMenu_3_Landscape`，主菜单/卡组页面中文显示正常；
  经代理并设置 `NoProxy=cdn.studio-prod.pokemon.com` 已写入用户配置。
- **持久化数据**：`LocalLow/pokemon/Pokemon TCG Live/` 下 `Quaxly.DesktopHost`、`Quaxly.Localization` 目录来自已安装的 Quaxly TCG，
  本项目未读取/复制其中翻译数据；仅从 `AppData/Local/Programs/QuaxlyTCG/resources/Unity.Font/` 复制了 Apache-2.0/OFL 许可的字体包
  `quaxly-localization-fonts.bundle` 与 `OFL-LICENSE.txt`（详见 `THIRD-PARTY-NOTICES.md`）。

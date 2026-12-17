# 第二阶段：旧汉化项目（Hill-98/ptcg-live-zh-mod）分析报告

- 仓库：https://github.com/Hill-98/ptcg-live-zh-mod （已归档）
- 分析方式：GitHub 慢速网络下使用 `git clone --filter=blob:none --no-checkout --depth 1` 取得完整文件树，
  再通过 `raw.githubusercontent.com` 拉取 `mod/`、`scripts/`、`manager/` 源码与小体积数据文件到
  `reference/legacy-src/`；共 70 个文件。
- 许可证：**GPL-3.0**（仓库根 `LICENSE`）。本项目复用了其翻译数据并参考了补丁思路，因此整体以
  GPL-3.0 发布，保留 `LICENSE` 与 `THIRD-PARTY-NOTICES.md` 中的版权/来源声明。

## 1. 仓库结构与各目录职责

| 路径 | 内容 |
| --- | --- |
| `mod/` | BepInEx 5 插件源码（C#，`netstandard2.1`，版本 0.2.11，GUID `c04dfa3f-14f5-40b8-9f63-1d2d13b29bb3`，程序集 `PTCGLiveZhMod`）及 5 个 Patch 类 |
| `manager/` | Electron + TypeScript 管理工具：安装/更新/卸载 BepInEx 与插件，调用 `NeuExt.PTCGLUtility.exe` 检测安装目录与进程运行状态 |
| `NeuExt.PTCGLUtility` | git 子模块（https://github.com/Hill-98/NeuExt.PTCGLUtility），C# 小工具，提供 `DetectPTCGLInstallDirectory`、`CheckPTCGLIsRunning` 子命令 |
| `databases/` | 卡牌英文原文索引：`names.json`、`attks-name.json`、`attks-text.json`（键为英文文本 MD5，值为 cardID 列表） |
| `databases_untranslated/` | 同上，但值为英文原文快照（翻译平台导出用） |
| `databases_zh-CN/` | 卡牌中文译文：`{md5(英文): 中文}` 三张表 |
| `text_untranslated/` | UI 文本英文快照：`all.json`（8,072 条）、`startup.json`（45 条） |
| `text_zh-CN/` | UI 中文译文：`all.json`（6,553 条）、`startup.json`（45 条），键为稳定 localization resource ID |
| `dictionary.json` | 宝可梦物种名术语表（1,959 条英文→官方简中名） |
| `fonts/` | `TextMeshPro_font.windows`（15,911,399 B）、`TextMeshPro_font.osx`（15,892,452 B）：老版本 Unity 打包的字体 AssetBundle，内含 `Assets/MiSans-Medium SDF.asset` |
| `scripts/` | Node 工具：`import-card-database.js`（从 `cards/<id>.txt` 生成哈希数据库）、`import-text.js`（合并未翻译文本）、`paratranz-json.js`（与 Paratranz 平台互导）、`extract-kuyo-assets.js`、`generate-meta-json.js`（本地卡图资源包元数据） |
| `BepInExOSXLoader/` | macOS 用 BepInEx 引导 DLL（BepInEx 二进制副本） |

插件运行时期望目录（`Plugin.BaseDirectory`，即插件所在目录）：
`assets/`（本地化卡图 AssetBundle，可选，带 `assets.provider` 署名文件）、`databases/{names,attks-name,attks-text}.txt`、
`text/*.txt`（由 manager 从 JSON 转成 `|key:value` 文本格式）、`fonts/TextMeshPro_font`、`disabled` 标记文件、`untranslated.txt`。

## 2. 加载机制

- BepInEx 5（Windows 通过 `winhttp.dll` + `doorstop_config.ini`；`manager/src/main/lib/BepInExManager.ts`
  检查 `winhttp.dll` 与 `BepInEx/core/` 下 12 个核心 DLL 判断安装）。
- 插件 `[BepInPlugin(GUID, "ptcg-live-zh-mod", "0.2.11")]`，`Awake()` 中：
  1. 绑定配置项（`[dump] DumpAllCards / DumpAllLocalizationText / DumpUntranslatedText`）；
  2. 若存在 `disabled` 文件直接返回；
  3. 读取 `text/*.txt`、`databases/*.txt`、`untranslated.txt` 到内存字典；
  4. `Harmony.CreateAndPatchAll` 应用 5 个 Patch 类；`AssemblyNamePatcher` 应用后立即 `UnpatchSelf()`（仅需在启动阶段生效）。
- 管理器在 macOS 上通过复制 `Tobey.BepInEx.Bootstrap.dll`/`BepInEx.Bootstrap.dll` 与 `UnityEngine.CoreModule.dll`
  的方式引导；Windows 上直接标准 BepInEx 文件布局（原项目 BepInEx 版本未在仓库中写明，使用 5.x 核心文件列表）。

## 3. 各补丁的替换机制（旧版游戏 API）

### 3.1 AssemblyNamePatcher
- `[HarmonyPatch(typeof(AssemblyName), "Create")]` 前缀把 `fillCodebase = false`。
- 注释说明用于修复“程序集路径存在非 ANSI 字符时发生异常”。PTCGL 安装路径含 `Pokémon` 的 `é`，
  在非 UTF-8 的 Windows ANSI 代码页下可能踩到该问题（当前机器 locale zh-CN/GBK）。

### 3.2 LocalizationPatcher
- `StartupLocalization.GetString(string locID)`（旧版命名空间 `TPCI.Localization`）：前缀查 `locTextTable`，
  命中则直接返回中文（`__result`）；后置把未命中的 `resourceID → __result` 记录到 `untranslated.txt`；
  `DumpAllLocalizationText` 时遍历 `__instance.locValues` 全量导出。
- `LocalizationManager.TryGetString(string resourceID, out string value)`：前缀查表命中直接返回；
  后置逻辑同上。
- `GameVersionInfo.GetGameVersion` 后置追加“中文化模组由 Hill-98 (小山) 制作 …”署名与版本号。

### 3.3 CardDatabasePatcher
- `ConfigCardDataTablesProvider.GetCardDataTables` 前缀（旧签名无参、从私有字段 `dataTables` 取表）：
  遍历每张 `CardDataTable` 的 `SourceDataTable.Rows`，逐行调用 `Plugin.LocCard(row)`。
- `LocCard(DataRow)` 使用 **英文原文 MD5 哈希**匹配：
  - `namesDatabase[md5(row["LocalizedCardName"])]` → 覆写 `LocalizedCardName`、`EN Card Name`、追加 `extraSearchText`；
  - `attksNameDatabase[md5(row["EN Attack Name" + suffix])]` → 覆写对应招式名列；
  - `attksTextDatabase[md5(row["EN Attack Text" + suffix])]` → 覆写对应招式文本列；
  - 以 `extraSearchText` 中的 `__zh_loc__` 标记防止重复处理。
- 两个富文本修正前缀：
  - `CardDataRowRichTextTransformer.ReplaceExLowerInCardNameWithSpriteTag`：`Regex.Replace(input, "-?ex$", " ex")`；
  - `ReplaceVInCardNameWithSpriteTag`：`Regex.Replace(richText, "V$", " V")`。
  目的：旧版英文名以 `" ex"`/`" V"` 结尾才触发 `<sprite>` 替换，中文名（如“喷火龙ex”）没有空格，需补空格。

### 3.4 AssetBundlePatcher
- `AssetBundleManager.DownloadOrLoadFromCacheBundle` 前缀：若本地 `assets/` 目录存在同名 AssetBundle
  （`bundleInfo.LocalizedBundleName`，如中文卡图包），则 `AssetBundle.LoadFromFile` 并写入
  `loadedBundles[bundleInfo.LocalizedBundleName]`、`bundleInfo.SetAssetBundle(bundle)`、`isLoading = false`，
  返回空协程跳过原下载逻辑。
- 用于“中文化卡牌图片”资源包（仓库未附带卡图，仅提供加载逻辑）。属于网络/资源加载层替换。

### 3.5 TextMeshProPatcher
- 对 `TextMeshPro` 与 `TextMeshProUGUI` 的 `SetLayoutDirty`、`SetMaterialDirty` 加前缀：
  - 从 `fonts/TextMeshPro_font` AssetBundle 加载 `TMP_FontAsset`（`Assets/MiSans-Medium SDF.asset`）与 `Material`，
    强制赋给 `__instance.font` 与 `__instance.fontSharedMaterial`；
  - `TextMeshProUGUI` 额外把名为 `TierText`、`StatName` 的非黑色文本改黑色，并把
    `overflowMode != Overflow && preferredWidth > 1 && bounds.extents == Vector3.zero` 的文本改为 `Overflow` 防止溢出裁剪。

## 4. 翻译词典格式

- UI 文本：`{ "<lowercase loc id>": "中文" }`（`text_zh-CN/all.json`、`startup.json`；启动器运行时转换为 `|key:value` 文本）。
- 卡牌：`{ "<md5(en)>": "中文" }`，三种表（卡名 / 招式名 / 招式效果）。所有招式共用哈希表，跨卡复用。
- 术语表：`dictionary.json` 为 `{ "Bulbasaur": "妙蛙种子", ... }` 物种名对照，供翻译参考（插件不直接加载）。
- 富文本约定：译文保留 `{G}` 等能量标记、`<sprite name="...">` 标签、`{0}` 格式化占位符、`<br>` 换行；
  `attks-name.json` 中特性（Ability）条目带 `[Ability] ` 前缀，例如 `"[Ability] 增值"`。
- 翻译工作流：Paratranz 项目 9617 ↔ `scripts/paratranz-json.js`（export/import），上下文由 `databases/names.json` 生成。

## 5. 与当前最新版游戏（1.45.1.1340455 / Unity 6000.3.5f2）的兼容性逐项评估

| 旧实现 | 当前游戏状态 | 兼容性结论 |
| --- | --- | --- |
| BepInEx 5 插件（netstandard2.1 + HarmonyX） | 仍为 Unity Mono 后端；BepInEx 5.4.23.6（Doorstop 4.6.0）可用 | **框架可复用**；BepInEx 插件 API 不变，但实机加载仍需验证（Unity 6.3.5f2 + 非 ASCII 路径） |
| `AssemblyName.Create` fillCodebase 补丁 | 安装路径同样含 `é` | **可能仍需要**；先观察 BepInEx 日志，如有程序集路径异常再启用 |
| `StartupLocalization.GetString(string locID)`（`TPCI.Localization`） | 类型移至全局命名空间、在 `TPCI.RainierClient.dll`；签名 `GetString(string locID, string localePassed = "")`；`LocValue` 字段相同 | **需调整**：补丁目标程序集/签名变更；已在新插件按类型名反射定位并匹配两参数签名 |
| `LocalizationManager.TryGetString(string, out string)` | 签名变为 `TryGetString(string resourceID, out string value, bool outputDebugLog = false)`，私有字段改名 `_loadedLocTable` | **需调整**：已按新签名前缀/后置注入，不再直接访问私有字段 |
| `GameVersionInfo.GetGameVersion` 署名后置 | `TPCI.Build.GameVersionInfo` 仍在 `TPCIBuildtoolsRuntime.dll` | 低优先级，可按需恢复 |
| `ConfigCardDataTablesProvider.GetCardDataTables` 前缀 + 私有 `ConcurrentBag` | 类型移至 `SharedLogicUtils.source.CardData.ConfigCardDataTablesProvider`，`GetCardDataTables()` 返回 `dataTables` 字段 | 旧前缀参数注入可能仍能工作，但依赖私有字段与加载完成时机；**新插件改为拦截 `CardDataRow` 构造函数**，对所有取行路径（`CardDataTable.Rows`、`GetCardDataRowById`、`QueryableCardDataTablesRepository`）都生效，更稳 |
| 卡名/招式哈希匹配（`md5(英文)`） | 卡表列名与结构基本一致（64 列），但新增了 `me1`–`me6` 等大量卡、且存在多语言列机制（`GetLanguageCodeFromSourceDataRow`） | **数据可复用**：已重新映射为稳定 `cardID` 键；插件严格要求按 `cardID` 匹配，不再用英文卡名/哈希匹配卡牌 |
| 覆写 `EN Card Name` | 当前代码中 `CalculatePrizeCardValue()` 等逻辑比较 `EnglishCardName == "Lillie's Poké Doll"` 等 | **不应覆写** `EN Card Name`，避免影响逻辑；新插件只改 `LocalizedCardName` 与招式列 |
| `ReplaceExLowerInCardNameWithSpriteTag` / `ReplaceVInCardNameWithSpriteTag` 补丁 | 两个方法仍存在，签名不变（含 `ICardFormatFlags` 参数） | **可直接复用**（新插件已移植） |
| `AssetBundleManager.DownloadOrLoadFromCacheBundle` 替换本地化资源包 | 方法变为 `private IEnumerator DownloadOrLoadFromCacheBundle(AssetBundleObject bundleInfo, EntityId bundleConsumerId, int priority = 0, WorkerProgress progressDelegate = null, int timeout = 30)`，内部字段/结构变化大；且卡图资源包命名变为 `{CardSetID}_{lang}_{number:000}` | **不复用**：旧补丁与新签名不兼容；且本项目的目标是文本汉化而非卡图汉化。保留为未来可选扩展 |
| TMP 字体强制替换（`SetLayoutDirty`/`SetMaterialDirty` 前缀） | `TextMeshPro`/`TextMeshProUGUI` 仍有这两个 override；但 `TMP_FontAsset` 生成管线升级，旧 AssetBundle 的 Unity 版本不匹配风险高 | 补丁点可参考，**字体资产不能直接复用**；新方案改为携带 OFL 字体文件，运行时 `TMP_FontAsset.CreateFontAsset(fontFilePath, ...)` 生成动态字体 |
| `dictionary.json` 物种术语表 | 官方简中译名 | **可直接复用**为术语表 |
| 旧翻译文本/数据库 | 最新文本表 10,725 key，旧译文覆盖 6,542（61.0%）；卡表 25,849 唯一卡，旧卡名覆盖 93.8%（唯一）、招式名 43.1%、招式文本 43.8% | **可复用为初版词典**，明示覆盖缺口，未译内容回退英文并记录导出 |
| 旧项目 scripts / manager | Electron 管理器内置 BepInEx 安装与 Paratranz 同步逻辑；UI 仅适配旧版 | 思路可借鉴；本项目用独立 PowerShell 脚本与 C# 工具重写 |

## 6. 可直接复用与不可复用的清单

可直接复用（遵守 GPL-3.0，保留署名）：

- `text_zh-CN/all.json`、`text_zh-CN/startup.json` → 新格式 `translations/zh-CN/ui.json`（6,555 条，统一小写 key）。
- `databases_zh-CN/*.json` + `databases_untranslated/*.json` → 按当前卡表 `cardID` 重新生成
  `translations/zh-CN/cards.json`（25,489 张卡含至少一项中文译文，0 冲突）。
- `dictionary.json` → `translations/zh-CN/dictionary.json`（1,959 条术语）。
- 补丁思路：`StartupLocalization` / `LocalizationManager` 拦截、`CardDataRow` 行内覆写、`ex`/`V` 后缀富文本修正、未翻译收集。

不可直接复用/需重写：

- 旧 DLL 二进制、旧 `.csproj` 引用路径（指向 `%LOCALAPPDATA%\omukade\rainier-shared\rainier-client\*.dll`，本机不存在）、
  BepInEx 预设配置与旧 AssetBundle（卡图包、字体包）。
- `AssetBundlePatcher`（API 已变且非文本汉化目标）。
- 旧 Electron manager 的安装逻辑（新环境、新 BepInEx 版本、新目录结构）。

## 7. 许可证义务

- 本项目源码与翻译数据以 **GPL-3.0** 分发，根目录保留完整 `LICENSE`。
- `THIRD-PARTY-NOTICES.md` 列明数据来源项目、URL、许可证及复用范围。
- 保留旧项目 README 中的翻译贡献者名单（见 `THIRD-PARTY-NOTICES.md` 引用）。
- BepInEx（LGPL-2.1）仅以未修改的官方发行包形式随安装脚本部署；HarmonyX（MIT）、Newtonsoft.Json（MIT）
  不随项目源码再分发（Newtonsoft.Json 直接使用游戏自带程序集）。

## 8. 补充（v0.2.0 方案调整）

在完成上述旧项目分析后，用户提供了 Quaxly 开源项目组（https://git.192168066.xyz/Quaxly ，Apache-2.0）的仓库线索。
经分析（详见 `reports/quaxly_reference_analysis.md`），Quaxly.Localization 对当前 1.45.x 版本的补丁点更精确：
通过 `ReplaceLocTable` 覆写文本表、`StartupLocalization.GetString` 后置替换、字体可用性门控 + TMP 字体包 fallback、
`BytesCardDataTableProvider.GetCardDataTable` 按 `archetypeID` 改写卡表。v0.2.0 已改用该架构（GPL-3.0 项目内按 Apache-2.0 注明来源使用），
旧项目仍然贡献了全部初始中文词典（`ui.json` 6,555 条、卡牌数据按 `archetypeID` 重映射）与 `ex`/`V` 富文本修正思路；
旧项目的 `TryGetString` 前缀方案、`AssetBundlePatcher`、旧字体 AssetBundle 与旧 Electron 管理器均未采用。

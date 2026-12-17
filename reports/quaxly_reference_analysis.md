# Quaxly 开源仓库参考分析与方案采纳说明

- 来源：https://git.192168066.xyz/Quaxly （Forgejo；Apache-2.0）
- 分析时间：2026-12-16
- 克隆到 `reference/quaxly/` 的仓库：
  - `Quaxly.Localization`（“汉化模组和服务器”，Apache-2.0，823 KB 源）
  - `Quaxly.DesktopHost`（“桌面插件宿主”，Apache-2.0，含 BepInEx 宿主子工程）
  - `Quaxly.PatchRuntime`（“插件运行时共享库”，Apache-2.0）
- 用户建议评估是否采用该仓库的方法；结论：**是，v0.2.0 已按该架构重构**（保留本项目 GPL-3.0 分发，Apache-2.0 部分按许可注明来源并随附许可证）。

## 1. Quaxly.Localization 的核心设计（经其 docs/ 与源码核对）

| 主题 | 做法 | 本项目是否采纳 |
| --- | --- | --- |
| 语言策略 | 保持游戏语言为 `en`，不新增语言代码（避免向官方服务发送未知语言代码、避免 `(Missing)` 标记） | 采纳 |
| 界面文本 | Postfix `LocalizationManager.ReplaceLocTable(LocalizationData.LocTable, Dictionary<string,string>)`（私有方法，主表/回退表唯一写入口），用 `LocTable.AddOrReplace` 只覆盖表中已有键；索引器 setter 对已有键会抛 `ArgumentException` 不可用 | 采纳（`LocTablePatch`） |
| 文本生效时机 | 字体可用且译文就绪后统一覆盖已记住的英文表；之后的新表在 Postfix 内即时覆盖 | 采纳（本项目译文在 Awake 同步加载，字体判定后立即覆盖并持续覆盖后续表） |
| 启动页文本 | Postfix `StartupLocalization.GetString(string locID, string localePassed)`；`__result` 非空、语言为 en、未开 DisplayLocIDs、字体可用时，按“强制文本 → ui → 内置 47 条启动译文”替换；记号不一致保留英文 | 采纳（`StartupTextPatch` + `StartupTextSelector` + `BuiltInStartupTexts`） |
| 语言名 English | `settings_en` / `settings_en_lower` 强制为“简体中文”；`LanguageSelect.Initialize` 把预制体里写死的 `English` TMP 文本改为“简体中文” | 采纳（`SpecialTexts` + `LanguageSelectPatch`） |
| 字体 | 游戏内置 62 个 TMP 字体资产全部无 CJK 字形且为静态图集；不替换游戏字体，改为加载同版本 Unity（6000.3.5f2）烘焙的字体包（`Regular/Medium/Bold` 三个 `TMP_FontAsset`，Noto Sans CJK SC），Medium 挂 `TMP_Settings.fallbackFontAssets`，再按 Akko 字体名映射（`FontWeightMap`）挂到对应资产的 `fallbackFontAssetTable`，场景加载与每 5 秒扫描补挂 | 采纳（`Fonts/*` + `FontInstaller` + `LocalizationState`） |
| 字体门控 | 无可用字体时**不应用任何文本汉化**（否则译文显示为方框/缺失字形），字体可用才应用 `ui`、`cards`、启动页译文与强制文本 | 采纳（`FontAvailability` / `AllowsTextLocalization`） |
| 卡牌数据库 | Postfix `BytesCardDataTableProvider.GetCardDataTable()`（线程池加载，表尚未发布），按 `archetypeID` 原地改写 `DataTable`：`EN Card Name`→`LocalizedCardName`（不改 `EN Card Name`）、`EN Attack Name[N]`、`EN Attack Text[N]`、`extraSearchText`、`evolvesInto`；空值不写；`union_function` 受保护；招式名额外校验 `[…]` 组数；先按原英文判定全部字段再统一写回 | 采纳（`CardDatabasePatch` 等价实现 + `CardTableTranslator` + `CardFieldMap`） |
| 格式记号校验 | `TextTokens`：`{…}`（含转义括号配对与单括号拒绝）、非排版标签（`<sprite>`/`<link>`/`<style>`/字面 `<date>` 等）、界面 `[…]` 占位符；多重集合比较顺序无关 | 采纳（`Core/TextTokens.cs`） |
| 维护公告时间 | `MaintenanceArgsPatch` 把 GameSettings 下发的 UTC 时间实参换算为本地时间并去掉格式串 UTC 标注 | 暂未采纳（后续可选；当前 1.45.1 启动公告样本 `_message=false`） |
| 卡图替换 | 用自建清单服务器 + Crunch+LZ4 卡图包，Postfix `AssetBundleRestWorker.Send` / Prefix `FinishDownloadBundle` 替换英文卡图为中文卡图 | 未采纳（本项目聚焦文本；卡图替换属后续可选项；旧项目用本地卡图 AssetBundle 覆写，Quaxly 改为网络分发） |
| 内容分发 | 仅本地字体包必需；译文走远端清单服务器并缓存到游戏公开数据目录 | 未采纳远端服务器；本项目从插件目录 `translations/zh-CN/` 读取本地词典，便于离线与独立更新 |

## 2. Quaxly.DesktopHost 的宿主方式（未整体采用）

- 其主宿主通过 Patcher 改写 `UnityEngine.CoreModule.dll`（`Application` 静态构造注入）引导非 BepInEx 注入；同时提供
  `Quaxly.DesktopHost.BepInEx`（BepInEx 5 插件宿主，`BepInExHostPlugin` + `PluginInstaller`），启动时先安装
  `MonoCodeBasePatch`（`AssemblyName.Create` 前缀 `fillCodebase=false`）修复非 ASCII 安装路径（`Pokémon` 的 `é` 导致
  `RuntimeAssembly.get_code_base` 抛 `ExecutionEngineException: Illegal byte sequence`），再装配各 Core 插件。
- 本项目保留标准 BepInEx 5.4.23.6 加载方式，仅采纳同一个 `AssemblyName.Create` 修复点（`src/PTCGL.Core/AssemblyNameFix.cs`），
  并且保持补丁全程生效（BepInEx 宿主也是在启动时安装后不撤销）。

## 3. 对当前版本游戏的关键验证结论（来自 Quaxly docs，已用本机 1.45.1 程序集复核）

- 本地化文本表唯一写入口为 `ReplaceLocTable`；`TryGetString` 每次查表，不是设值入口。因此“覆写文本表”能一次性覆盖
  `LocText`、`TMP_Text.localizationManager`、`DynamicStringProvider` 等所有消费者，且无需对每次查表做前缀拦截。
- `_loadedLocTable` / `_fallbackLocTable` 对应主表与回退表；`LocalizationSettings.GetLanguageTag()` 默认 `en`。
- 字体包需与游戏同版本 Unity 烘焙（本机无 Unity Editor，采用 Quaxly 已发布的 `quaxly-localization-fonts.bundle`，
  见 `translations/zh-CN/fonts/README.md` 与 `THIRD-PARTY-NOTICES.md`）。
- 卡牌 `CardDataRow` 的 `languageCode` 取自表名最后一段（`*_EN` → `EN`）；`CardActionDataRow` 使用 `cards` 用途语言 `en`，
  两者都落到 `EN Attack Name*` / `EN Attack Text*` 列，因此原地改写 EN 列即可覆盖卡牌列表、详情与对战日志。
- `LocalizedCardName` 用于显示与排序；`EN Card Name` 用于基本能量判定、构筑合法性（按英文名分组）与特殊卡名逻辑，不能改写。

## 4. 本项目在参考基础上做的适配

- 翻译数据改为本地文件加载（沿用 GPL 数据的 UI 词典与按 archetypeID 重新映射的卡牌字段词典），不依赖远端清单服务器。
- 不做卡图替换、网络代理插件（Quaxly.NetProxy 等网络层插件与本项目无关；本项目仅提供可选标准 HTTP 代理配置）。
- 修正/规避 Quaxly 未遇到的问题：BepInEx 插件组件在 `RestartProject`（重试按钮）销毁全部 GameObject 时会被销毁，
  因此不在 `OnDestroy` 中撤销 Harmony 补丁，并在文本表覆写后立即落盘诊断文件。
- 保留旧项目的 `ex`/`V` 卡名后缀富文本修正（中文卡名如“喷火龙ex”无空格时补充空格以触发 `<sprite>`）。

## 5. 许可处理

- `licenses/Apache-2.0.txt` 为本项目引用的 Apache-2.0 全文；
- `THIRD-PARTY-NOTICES.md` 列明 Quaxly 项目地址、被移植的要点及字体包来源；
- 移植的源文件头部保留 `Ported from Quaxly.Localization (Apache-2.0)` 注释；
- 复制进仓库的 `quaxly-localization-fonts.bundle` 为 Quaxly.Localization `FontBuilder`（Apache-2.0）基于 Noto Sans CJK SC
  （SIL OFL 1.1）生成的字体包，随附 `OFL-LICENSE.txt`。

# 测试报告

- 测试日期：2026-12-16
- 测试环境：Windows 11 Pro 10.0.26300 x64，Pokémon TCG Live 1.45.1.1340455（Unity 6000.3.5f2 / Mono）
- 游戏安装目录：`C:\Users\hanlu\The Pokémon Company International\Pokémon Trading Card Game Live`
- 插件版本：v0.2.0（BepInEx 5.4.23.6 / Doorstop 4.6.0）
- 说明：原进程 19:49 启动的游戏经用户确认后关闭；后续均由测试脚本直接启动 `Pokemon TCG Live.exe` 并在测试结束后关闭自己启动的进程。未进行任何在线对战、卡组提交或账号操作；仅到达主菜单、卡组列表与对战通行证页面。

## 1. 测试结论汇总

| 测试项 | 结果 | 证据 |
| --- | --- | --- |
| BepInEx 5.4.23.6 在 Unity 6000.3.5f2 Mono 上加载 | 通过 | `LogOutput.log`：`Running under Unity v6000.3.5.4171964`；`Loading [PTCGL Simplified Chinese Mod 0.2.0]`；`Chainloader startup complete` |
| 插件补丁安装 | 通过 | 日志：`Patched LocalizationManager.ReplaceLocTable / StartupLocalization.GetString / LanguageSelect.Initialize / BytesCardDataTableProvider.GetCardDataTable / ReplaceExLowerInCardNameWithSpriteTag / ReplaceVInCardNameWithSpriteTag`，无 Error |
| 非 ASCII 路径（`Pokémon`）兼容 | 通过（修复后） | 修复前 Harmony 报 `ExecutionEngineException: Illegal byte sequence`（`AssemblyName.Create` → `get_code_base`）；加入 `AssemblyNameFix` 后全部补丁成功 |
| 中文字体包加载与 fallback 挂接 | 通过 | 日志：`Chinese font bundle loaded; fallbacks attached to 0 currently loaded TMP font assets` → 场景加载后 `attached to 10 newly loaded TMP font assets`；后续主菜单 `attached to 8 ...` |
| 字体门控 | 通过（代码审查 + 门控日志） | 字体可用时 `Font gate: Chinese font available`；字体不可用时走 `No usable Chinese font ... translations are NOT applied` 分支（可控逻辑，见 `LocalizationState.DecideFont`） |
| 加载页中文显示（无方框/空白） | 通过 | `reports/screenshots/launch_mid.png`（“正在加载资源 15/61”、“正在捕捉野生宝可梦 36/61”）、`retry_before.png`（“正在从服务器加载数据 10/61”） |
| 启动错误弹窗/按钮中文 | 通过 | `retry_before.png`：“找不到网络连接。请检查您的网络并重试。”按钮“重试”；另见 10011 弹窗“加载 Pokémon TCG Live 时出现问题。请重试。错误：10011” |
| 界面文本表覆写 | 通过 | 日志：`Localization table overlaid: 6502 translated, 44 kept English (token mismatch), 9 translation keys not present in this game table.`（主表+回退表各一次） |
| 主菜单中文 | 通过 | `reports/screenshots/mainmenu.png`：主页/卡组/个人资料/商店/对战通行证/开始对战/个人资料/火暴兽卡组/对战通行证 等 |
| 卡组页面中文 | 通过 | `reports/screenshots/decks.png`：标准赛制/只显示有效卡组/最近编辑/收藏/所有/搜索卡组/创建卡组/无效卡组!/定制/编辑卡组/测试卡组/这副卡组无效/不能携带禁止卡或不能在赛制中使用的卡牌。/只能包含已拥有的卡牌。 等；仍有个别英文（见问题清单） |
| 卡牌数据库改写 | 通过（内存改写日志） | 日志：`Card tables localized: tables=81/80, rows=16121, fields=65975, tokenMismatchSkipped=104, protectedSkipped=24`（按 40 张表节流打印，最终累计约 165 张表） |
| 卡面图片文字 | 未汉化（设计范围外） | 卡组/对战通行证截图中的卡牌为英文卡图资源包（位图）；文本数据库已汉化，见问题清单第 3 项 |
| 重试（Retry）后保持中文 | 通过（修复后） | 复现：断网代理 `127.0.0.1:9` 触发错误弹窗 → 自动点击“重试” → `Restart`/`PreLoad`/`initialize` 场景重载；修复前 `retry_after.png` 为英文，修复后（不再在 OnDestroy 撤销补丁）重试后弹窗与加载文字仍为中文 |
| 未翻译文本导出 | 通过 | `untranslated/ui_untranslated.json` 4,178 键；`untranslated/ui_token_mismatch.json` 44 键（主菜单加载后实际生成） |
| 版本状态写入 | 通过 | `state/version-state.json`：pluginVersion 0.2.0 / gameVersion 1.45.1 / unityVersion 6000.3.5f2 |
| 代理配置 | 通过（客户端路由生效） | 日志：`Proxy: game process proxy set to http://127.0.0.1:7890/ (bypass: cdn.studio-prod.pokemon.com)`；通过日志代理观测到游戏 CONNECT 目标含 `www.gstatic.com`、`www.google.com`、`www.pokemon.com`、`cdn.studio-prod.pokemon.com`、`access.pokemon.com`、`me.pokemon.com` |
| 原始游戏文件未被修改 | 通过 | 对照 `reports/game_manifest_before_install.json`：482 个基线文件全部存在且 SHA-256 未变化（0 changed / 0 missing）；仅新增 BepInEx 与插件文件 |

## 2. 复现与测试脚本

- `scripts/Test-Launch.ps1`：清除开发者 shell 的代理环境变量后启动游戏，等待插件启动日志，延迟截取游戏窗口截图后关闭；用于加载页/主菜单验证。
- `scripts/Test-MainMenu.ps1`：等待日志 `main menu scene loaded`，截主菜单并按窗口相对坐标点击“卡组”等标签截图。
- `scripts/Test-Retry.ps1`：等待日志出现 `startup text: locID='app_error_...'`（错误弹窗），点击主按钮（重试）并截前后对比图。
- 诊断辅助：`tools-extract/logproxy.mjs`（本地 7899 → Clash 7890 的 CONNECT 目标日志代理，仅开发诊断用）。

## 3. 测试中发现并修复的问题

1. **Harmony 补丁失败**：`Pokemon TCG Live` 安装路径含 `é`，Mono 的 `RuntimeAssembly.get_code_base` 抛 `Illegal byte sequence`，导致
   `LocalizationManager`/`StartupLocalization` 补丁失败（首轮日志）。修复：`AssemblyNameFix` 前缀把 `AssemblyName.Create` 的
   `fillCodebase` 设为 `false`（与旧项目/Quaxly 相同做法），并保持全程生效。
2. **加载页中文空白/英文消失**：首版在无中文字体时直接返回中文，TMP 缺字形不渲染。修复：改为 Quaxly 式字体门控，先装字体包再启用文本汉化。
3. **`ReplaceVInCardNameWithSpriteTag` 未打上**：该方法是 `private`，反射改用 `NonPublic` 后成功。
4. **重试后全部变回英文**：`GameManager.RestartProject` 销毁场景内所有 GameObject（包括 BepInEx 管理器与插件组件），
   旧 `OnDestroy` 调用 `_harmony.UnpatchSelf()` 撤销全部补丁。修复：`OnDestroy` 仅刷新诊断文件，不再撤销补丁；并在文本表覆写后立即落盘诊断文件。
5. **`Test-Retry` 误判**：断网故障路径为 `app_error_connection`（10/61）而非 `app_error_failed_load`（15/61），测试脚本检测模式扩展为 `app_error_`。

## 3.1 卡图（卡面图片）中文化测试（v0.3.0，2026-12-17）

实现：`CardImageHooks` Prefix `AssetBundleManager.DownloadOrLoadFromCacheBundle` + Prefix `AssetBundleObject.CancelRestCall`；
英文卡图包名匹配 `^[a-z0-9][a-z0-9.\-]*_en_\d{3,}(?:_t)?$`；从清单服务器下载、校验 MD5 前 8 字节 base64url 哈希、缓存到 `cards-cache/`、
`AssetBundle.LoadFromFileAsync` 加载后 `SetAssetBundle` 并登记到 `loadedBundles`。失败走游戏原始加载器。

测试记录（游戏 1.45.1 / Unity 6000.3.5f2，通过 `Diagnostics.CardImageSelfTestBundle=me1_en_076` 自动触发，插件日志 `BepInEx/LogOutput.log`）：

| 用例 | 结果 |
| --- | --- |
| 外部校验：下载 `https://p-locale.mivm.cn/windows/bundles/me1_en_076` | 150,990 字节，MD5 前 8 字节 base64url = `ugoxmwmPZRs`，与清单一致，`UnityFS ... 6000.3.5f2` |
| 清单拉取 | `Card image manifest loaded: 31932 bundles.`（1,191,716 字节） |
| 插件内 UnityWebRequest 下载 + 哈希 + 加载 | `hash ok, bytes=150990`；`PASSED, bundle loaded, assets=7 first=materialmanifest` |
| 经游戏真实 `AssetBundleManager.LoadAssetBundle("me1_en_076")` 走完整补丁链（中文替换） | `Chinese card image loaded: me1_en_076 (total 1)`；`MANAGER STAGE PASSED, bundle handed to game, assets=7` |
| 回退路径（清单为空 `file:///.../manifest_empty.json`，请求 `me1_en_076`） | 命中 `card image self-test: bundle not in manifest`，回退游戏原始加载器，`MANAGER STAGE PASSED, bundle handed to game, assets=4`（英文卡图包） |
| 本地缓存路径（预置 `cards-cache/me1_en_076.bundle`） | 直接加载缓存并交付游戏，`MANAGER STAGE PASSED, assets=7` |
| 期间发现并修复 | ① Harmony 前缀内 `MethodInfo.Invoke` 调用原方法会递归 `StackOverflowException`，改为仅在创建原迭代器（未执行方法体）期间临时 `Unpatch` 前缀再 `Patch`；② `CancelRestCall` 对空 `assetBundleRest` 的空引用，增加前缀保护并按加载代号丢弃已取消结果；③ 移除对 `bundleDependencies` 的跳过（依赖由游戏在调用前加载） |
| 后续真实验证（v0.3.1 代理修复后） | 游戏启动进入主菜单阶段即自动触发卡图请求，日志累计 `Chinese card image loaded` 107 个中文卡图包并缓存于 `cards-cache/`（真实游戏界面加载路径生效）；因桌面仍为非交互状态，未做卡组界面人工截图 |

## 3.2 代理覆盖测试（v0.3.1，2026-12-17，Clash Verge 关闭 TUN 仅 7890）

参考小天冠山加速器分析见 [quaxly_accelerator_analysis.md](quaxly_accelerator_analysis.md)。

| 场景 | 结果 |
| --- | --- |
| v0.3.0，仅环境变量 + DefaultWebProxy，`ProxyUrl=http://127.0.0.1:7890`、`NoProxy=cdn.studio-prod.pokemon.com` | 用户复现 15/61 报 10011；`Player.log` 3 条 `Curl error 28: Connection timed out after 5000/5001 milliseconds`（`NetworkHandler.CheckInternetConnection` 的 3 个 5 秒探针依次超时） |
| 仅新增探针超时 15 秒 | 日志 `Connectivity probe via proxy: connected=True after 1 request(s)`，但随后出现 `Got error response: Forbidden`，160 秒内未进入主菜单（缺失的 WebSocket/HttpWebRequest 代理环节导致） |
| v0.3.1 补齐 `UNITY_PROXYSERVER`/`UNITY_NOPROXY`、`HttpWebRequest.GetServicePoint` 实例代理、`WebSocketHandle.ConnectSocketAsync` HTTP CONNECT 隧道、`Dispose` 取消 | 启动日志 `Patched HttpWebRequest.GetServicePoint`、`Patched WebSocketHandle.ConnectSocketAsync`；`Connectivity probe via proxy: connected=True after 1 request(s)`；进入主菜单 `main menu scene loaded: MainMenu_3_Landscape`；卡图清单 `Card image manifest loaded: 31932 bundles.`；`Chinese card image loaded` 累计 107 个包（含 `me5-5_en_126`、`me6_en_*_t` 等），`Player.log` 无 Curl 错误 |
| v0.3.1 最终构建（版本号 0.3.1）复测 | `PTCGL Simplified Chinese Mod v0.3.1 starting`、三项代理补丁日志齐全、`main menu scene loaded`、`Chinese card image loaded: me6_en_001_t (total 1)` |
| 旁证：`curl.exe -x http://127.0.0.1:7890 http://www.gstatic.com` 等 | 代理链路本身可用，但耗时在 1–8 秒间波动，说明 5 秒探针超时会造成误报 |

## 4. 已知问题与限制（未解决 / 待后续阶段）

1. **网络加载不稳定（环境问题，非 Mod 引起）**：
   - 本机在 10/61 曾因连通性检查域名（`www.google.com`/`www.gstatic.com`）不可达报“找不到网络连接”；
   - 在 15/61 曾因 `cdn.studio-prod.pokemon.com` 经本机 7890 代理超时（curl 实测 `-x http://127.0.0.1:7890` 5 秒超时，直连 1 秒内返回 403）报错误 10011；
   - 已在用户配置中设置 `ProxyUrl=http://127.0.0.1:7890`、`NoProxy=cdn.studio-prod.pokemon.com`，并验证 `NO_PROXY` 对 libcurl 生效（curl 环境变量方式 CDN 走直连返回 403、google 走代理返回 204）；
   - 长时间直接启动（约 200 秒）曾完整进入主菜单；重试弹窗/加载页中文不受影响。
2. **界面仍有英文**：
   - 未翻译键：主菜单/卡组页出现 `CARD DEX`、`Must have exactly 60 cards.`、`Play a match with 1 ★ Pokémon in your deck.`、`LEARN`、`BUILD & BATTLE` 等（新版本新增或旧词典缺失，已导出到 `ui_untranslated.json`）。
   - 44 个已有译文但格式记号与当前英文不一致的键保留英文（`ui_token_mismatch.json`）。
   - 卡组名如 `Pikachu ex`、`DJW`、`Mega Lucario ex` 等属于玩家保存的卡组名称/服务端数据，不走本地化表。
3. **卡牌“仍是英文”**：
   - 收藏、卡组、对战通行证里的卡牌卡面原为服务器下发的**英文卡面图片资源包**，文字烘焙在位图中；v0.3.0 已实现从 Quaxly 清单服务器下载中文卡图包替换（见 3.1 节），清单未收录的新系列/下载失败时回退英文卡面。
   - 卡牌数据库文本（`LocalizedCardName`、招式名列/文本列、`extraSearchText`、`evolvesInto`）已在加载时内存改写：日志显示 165 张 EN 卡表约 16k+ 行 / 66k+ 字段写入译文；卡牌名称列表、卡牌详情、对战日志与卡面文字覆盖等文本路径应显示中文。
   - 旧词典覆盖缺口：卡牌招式名/效果唯一文本仅约 43% 有译文，`me1`–`me6` 等新系列缺失较多，未译字段回退英文。
   - 本报告未进行实际对战与卡牌详情弹窗截图验证（避免在线对战/账号操作）；卡牌文本路径的正确性依据反编译的读取链（`CardDataRow.GetLocalizedActionName/Text`、`CardActionDataRow.Name/Text`）+ 数据库写入日志推断。
4. **维护公告时间补丁**（Quaxly `MaintenanceArgsPatch`）未实现。
5. **完整 Updater 差异报告与 C# 工具**（`tools/ExtractText`、`CompareDatabase`、`ValidateTranslation`）尚未实现；目前仅有 `tools-extract/` 下的 Node 原型脚本（卡表解码、词典重建、覆盖度统计）。
6. **字体包来源**：本机无 Unity Editor，无法自行烘焙字体包；当前使用 Quaxly 发行包内的 `quaxly-localization-fonts.bundle`（Unity 6000.3.5f2，Noto Sans CJK SC，OFL-1.1，Apache-2.0 工具产物），并已在第三方声明中注明。字体包体积 34 MB，加载后占用约 96 MiB 显存（3 字重 × 2 页 4096² Alpha8）。
7. **文本溢出**：主菜单/卡组页未见明显溢出；卡名/长效果文本的换行与溢出尚未系统测试（Quaxly 另有资料页玩家名视口补丁，未移植）。
8. **与 Quaxly TCG 共存**：两套注入宿主不应同时运行；测试均直接启动 `Pokemon TCG Live.exe`。Quaxly 的 NetProxy/LoginXC 等网络插件未使用、未改动。

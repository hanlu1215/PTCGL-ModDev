# 更新日志

## v0.5.2 — 2026-12-20

### 修复

- **基本能量被限制 4 张**：`LanBridge` 的 G 标标准赛制校验补丁此前把全部 G 标卡都加入
  `MoreThanFourOfSameCard` 同名卡 4 张限制规则，导致 G 标基本能量也被限制为 4 张。现改为调用
  `CardDataRow.IsBasicEnergy()`（并以卡牌格式字符 `R` 兜底）排除基本能量，基本能量不再受 4 张限制，
  但仍正常计入卡组 60 张、赛制合法性与基础宝可梦校验；特殊能量继续按规则限制 4 张。

### 变更

- **客户端压缩包精简**：新增精简版 `docs/用户指引.txt`，打包时放到压缩包根目录 `用户指引.txt`；
  压缩包不再包含 README / INSTALL / CHANGELOG / CLIENT_USAGE / RELEASE_NOTES 等开发文档，
  仅保留运行文件、用户指引与 LICENSE / THIRD-PARTY-NOTICES / licenses 许可文件。
- 客户端管理器版本更新为 `0.5.2`，重新编译 `PTCGL.LanBridge.dll` 与 `PTCGL.ClientManager.exe` 并打包
  `dist/PTCGL.Client-0.5.2.zip`。
- 文档同步更新：README、INSTALL、CLIENT_USAGE、RELEASE_NOTES、服务端 README 与 DEPLOY.md。

## v0.5.1 — 2026-12-20

### 变更

- **测试卡组 AI 卡组随机化**：服务端不再固定使用第一套 AI 卡组，而是每次创建测试卡组 AI 对局时从 43 套
  60 张强势 / 官方卡组中随机选择一套：
  - 14 套官方 AI 卡组（`ai-decks_0.0`，含 Dragapult ex、Mega Charizard X、Mega Lucario 等）；
  - 6 套当前对战卡组（`me-battle-decks_0.0`）；
  - 20 套当前对战通行证 / 赛事卡组（ME1–ME6、Mega Rayquaza、Mega Malamar、Mew ex、Sylveon ex、Zekrom ex、Reshiram ex、WCS Jellicent ex 等）；
  - 3 套经典 SV 卡组（Gardevoir ex、Charizard ex、Dragapult ex）。
  服务端日志会输出 `AI deck pool built: 43 strong decks` 与每次选择的 `AI test-deck selected random deck: ...`。
- **离线 AI 难度增强（客户端 `LanBridge`）**：新增 `OfflineAiTuning` Harmony 补丁（带异常保护与回退）：
  - 每回合操作上限由 10 次提高到 28 次（通过 transpiler 改写 `operationMax` 读取，避免 Mono 对只读字段的限制）；
  - 手牌优先级排序：优先使用搜索 / 抽卡 / 能量加速类物品与支援者，Boss's Orders 留作后手；
  - 攻击选择：按实际伤害与能量消耗评分，优先执行最高收益的合法攻击；
  - 首发选择：优先高 HP / 可进化的基础宝可梦。
- **发布文档整理**：新增 [docs/CLIENT_USAGE.md](docs/CLIENT_USAGE.md)（客户端完整使用说明）、
  [docs/RELEASE_NOTES.md](docs/RELEASE_NOTES.md)（发行清单与校验值），更新 README、INSTALL、服务端 README 与 [DEPLOY.md](ptcgl-lan-server/DEPLOY.md)；
  同步管理器版本至 `0.5.1` 并重新打包绿色客户端。
- 服务端自动测试扩展到 20 项，新增“测试卡组 AI 随机选择 60 张强势卡组”覆盖。

## v0.5.0 — 2026-12-20

### 变更

- **客户端支持“离线 / 在线”卡图资源切换**：管理器模式二新增“卡图资源”单选：
  `离线（局域网）` 使用私服的 `/cdn/ptcgl-locale/windows/manifest.json` 中文卡图镜像（配合离线资源包可完全断网）；
  `在线（互联网）` 使用 `https://p-locale.mivm.cn/windows/manifest.json` 在线卡图源。切换会写入
  `BepInEx\config\ptcgl.zh-cn.mod.cfg`，并保存到 `settings.ini` 的 `CardImageSource`。
- 新增命令行：`--set-card-source <offline|online>`，`--install-private <servicesUrl> [offline|online]`；
  `--status` 输出 `CARD_IMAGE_SOURCE` 与 `ACTIVE_CARD_IMAGE_MANIFEST_URL`。
- 保存服务器地址时，若当前为离线模式会同步更新局域网卡图清单地址；切换到“汉化 + 代理”官方模式时自动改回在线卡图源。
- 调整管理器窗口与注释布局（窗口高度 798、提示文字改用 8.5pt 字号、加宽服务器/证书输入框），修复提示文字被按钮或边框遮挡的问题。

## v0.3.9 — 2026-12-17

### 变更

- **管理器图标改为原创手绘风皮卡丘**：不再使用与官方相同的游戏图标；新增
  `tools-extract/make_pikachu_icon.cs`（System.Drawing 矢量绘制，7 个尺寸 16–256px PNG-ICO），
  生成 `tools/PTCGL.ModManager/app.ico`（约 18 KB），由 `build-manager.ps1` 通过 `/win32icon` 嵌入 exe，
  窗口标题栏/任务栏使用同一图标。

## v0.3.7 — 2026-12-17

### 变更

- **管理器代理示例可选中复制**：代理地址与绕过直连输入框后面的“例：…”改为只读无边框文本框，
  支持鼠标拖选、Ctrl+A、Ctrl+C 及右键复制（仍不可编辑）。

## v0.3.6 — 2026-12-17

### 修复 / 变更

- **修复全新电脑代理栏空白**：旧版本可能已生成内容为空的 `settings.ini`（继承空白插件配置），
  导致新版本不再填入默认值；现当 `ProxyUrl`/`NoProxy` 为空时一律回退内置预设
  `http://127.0.0.1:7890` / `cdn.studio-prod.pokemon.com`，并忽略已有游戏配置中的空白值。
- **管理器完全绿色化**：便携模式下设置与备份改存放到程序目录
  （`settings.ini`、`backups\`），不再写入 `%APPDATA%` / `%LOCALAPPDATA%`；
  删除管理器文件夹即无残留（旧版本留下的 `%APPDATA%\PTCGL.ModManager` 与
  `%LOCALAPPDATA%\PTCGL.ModManager` 可手动删除）。

## v0.3.5 — 2026-12-17

### 变更

- **管理器默认代理预设**：全新电脑首次打开管理器时默认填入 `ProxyUrl=http://127.0.0.1:7890`、
  `NoProxy=cdn.studio-prod.pokemon.com`，无需手动修改；若游戏已有插件配置则自动继承原值。
  安装汉化时自动写入游戏配置；用户主动清空并保存代理地址仍可关闭代理。

## v0.3.4 — 2026-12-17

### 修复

- **管理器启动不再弹出命令行窗口**：`PTCGL.ModManager.exe` 改为 Windows GUI 子系统（`/target:winexe`），双击/启动器启动时不再创建控制台窗口；命令行模式（`--status`/`--install`/`--uninstall`/`--set-proxy`）通过 `AttachConsole` 附加到调用终端并正常输出。

## v0.3.3 — 2026-12-17

### 修复

- **管理器界面**：重排“网络代理”分组布局（文本框 240px、提示文本与输入框同步缩短、表单高度 556），修复「保存代理设置」按钮被示例提示文字遮挡的问题；补充底部说明行。

## v0.3.2 — 2026-12-17

### 变更

- **管理器精简为“安装 / 卸载”两个操作**（按使用方式：要么使用本插件汉化 + 代理，要么完全卸载改用 Quaxly）：
  - 移除“关闭汉化（原版）”“重新安装汉化”“仅卸载汉化插件”按钮及对应 CLI 参数；
  - 「安装汉化（含 BepInEx）」= 安装/更新（插件版本变化时覆盖并备份，同版本保留 `cards-cache` 缓存）并启用；
  - 「卸载汉化（含 BepInEx）」= 完整卸载插件与由本工具安装的 BepInEx；
  - CLI：`--status | --install | --uninstall | --set-proxy <url> <noProxy>`（保留 `--enable`/`--uninstall-all` 别名）；
  - 文档（README / INSTALL / docs\使用说明.txt）同步更新。

## v0.2.0 — 2026-12-16

### 变更（改用 Quaxly 开源方案架构）

- **界面文本**：改为 Postfix `LocalizationManager.ReplaceLocTable`，把译文直接覆写进游戏文本表（`LocTable.AddOrReplace`），
  取代原先拦截 `TryGetString` 的方案；只覆盖表内已有键、比较格式记号（`{…}`/非排版标签/`[…]`），仅 `en` 语言生效。
- **启动页文本**：改为 Postfix `StartupLocalization.GetString`，支持 `ui.json` → 内置 47 条启动译文回退，
  以及 `settings_en` → `简体中文` 强制文本与 `LanguageSelect.Initialize` 的 `English` 字面量替换。
- **中文字体**：引入 TMP 字体包（Noto Sans CJK SC Regular/Medium/Bold，30 万字库静态 SDF）与字体门控：
  首个场景加载时装入字体包，Medium 挂入 `TMP_Settings.fallbackFontAssets`，各字重按 Akko 字体名挂入对应 `fallbackFontAssetTable`，
  场景切换与每 5 秒补挂新载入字体；字体不可用时**不应用任何文本汉化**，游戏保持英文。
- **卡牌数据库**：改为 Postfix `BytesCardDataTableProvider.GetCardDataTable`，按稳定 `archetypeID` 在线程池加载阶段
  原地改写 `DataTable` 的 `LocalizedCardName`、`EN Attack Name[ N]`、`EN Attack Text[ N]`、`extraSearchText`、`evolvesInto`；
  保护 `union_function` 等值；保留 `EN Card Name` 英文；保留 `ex`/`V` 后缀富文本修正。
- **翻译数据**：`cards.json` 重新生成为 `archetypeID → 列名 → 译文` 结构（10,246 个原型 / 164,237 个字段），
  同原型多印次冲突按多数票合并；`ui.json` 统一小写 key（6,555 条）。
- **未翻译导出**：文本表覆写时导出 `untranslated/ui_untranslated.json`（4,178 键）与 `untranslated/ui_token_mismatch.json`（44 键），
  并在覆写后立即落盘（不再依赖插件 `Update` 定时器）。
- **代理配置**：新增 `[Network] ProxyUrl` / `NoProxy` 可选配置（默认关闭），仅对游戏进程设置标准代理环境变量与
  `WebRequest.DefaultWebProxy`，用于客户端网络环境需要代理的情况。
- **版本记录**：插件版本升至 0.2.0，启动时写入 `state/version-state.json`，游戏版本变化时告警。

### 修复

- **非 ASCII 安装路径**：Harmony 编译补丁时报 `ExecutionEngineException: String conversion error: Illegal byte sequence`
  （`AssemblyName.Create` 读取含 `é` 的 `CodeBase`），新增 `AssemblyNameFix` 并全程生效。
- **重试（Retry）后变回英文**：`GameManager.RestartProject` 会销毁场景中全部 GameObject（含 BepInEx 管理器与插件组件），
  原 `OnDestroy` 中 `UnpatchSelf()` 导致所有补丁被撤销；现不再卸载补丁，重试后加载页与弹窗保持中文。
- **加载页英文消失且中文空白**：首版在无中文字体时直接返回中文导致缺字形；现以字体可用性门控文本汉化。
- **`ReplaceVInCardNameWithSpriteTag` 为私有方法**：反射改用 `Public | NonPublic | Instance`。

## v0.1.0 — 2026-12-16（开发中间版本，未正式发布）

- 第一阶段环境检测、旧项目分析、BepInEx 5.4.23.6 安装与最小可运行插件（UI/卡牌补丁初版）。

## 2026-12-17 更新（v0.2.0 构建补充）

### 新增

- **图形化管理器 `PTCGL.ModManager.exe`**（WinForms，.NET Framework 4.x，位于项目根目录；源码 `tools/PTCGL.ModManager/`，`scripts/build-manager.ps1` 编译，`启动汉化管理器.cmd` 启动）：
  - 状态显示：游戏目录/进程、BepInEx、插件、词典版本、汉化状态；
  - 一键「开启汉化 / 启用」「关闭汉化（原版）」「重新安装汉化」「仅卸载汉化插件」「完整卸载（含 BepInEx）」；
  - 代理设置编辑与保存（首次运行自动继承现有 `ptcgl.zh-cn.mod.cfg` 中的 `ProxyUrl`/`NoProxy`）；
  - 命令行模式：`--status / --enable / --disable / --reinstall / --uninstall-plugin / --uninstall-all / --set-proxy`。
- **便携发布包（方案 A，v0.3.1）**：新增 `scripts/package-release.ps1` 与 `docs/使用说明.txt`。管理器支持便携布局：
  自动识别 exe 同目录 `payload\plugin` 与 `payload\bepinex`（开发目录回退 `build\out\plugins`、`.tools\bepinex\unpacked`）；
  便携模式设置存于 `%APPDATA%\PTCGL.ModManager\settings.ini`，重装备份存于 `%LOCALAPPDATA%\PTCGL.ModManager\backups\`。
  产物：`dist\PTCGL.ModManager-0.3.1\` 目录与 `dist\PTCGL.ModManager-0.3.1.zip`（31.5 MB，附 SHA-256）。已用解压后的发布包实测
  `--uninstall-all` → `--enable`（从 payload 重装 BepInEx 与插件）→ 启动进入主菜单并加载中文卡图。
  `build-manager.ps1` 在根目录 exe 被占用时改为警告并保留 `build\out` 产物。
- **代理覆盖补齐（v0.3.1，修复“仅挂 7890 不进、开 TUN 能进”）**：参考小天冠山加速器 `Quaxly.NetProxy` 的实现补齐此前遗漏的代理环节：
  - `ProxyConfig` 增加 `UNITY_PROXYSERVER`/`UNITY_NOPROXY`（Unity 原生 UnityWebRequest 代理变量）并保存活动代理状态与 `NoProxy` 主机判断；
  - 新增 `src/PTCGL.Core/ProxyStacksPatch.cs`：Patch `HttpWebRequest.GetServicePoint` 强制实例代理并清空 ServicePoint 缓存；Patch Mono `WebSocketHandle.ConnectSocketAsync`/`Dispose`，让 `ClientWebSocket` 经 HTTP CONNECT 隧道走代理（原环境变量/DefaultWebProxy 对 WebSocket 无效）；
  - 新增 `src/PTCGL.Core/NetworkProbePatch.cs`：代理模式下将启动连通性探针 `NetworkHandler.CheckInternetConnection` 的单次超时由 5 秒放宽为 15 秒（同一批地址、真实请求、相同成功判定）；
  - 实测（Clash Verge 关闭 TUN，仅 7890）：v0.3.1 通过 15/61 并进入主菜单，日志出现 `Connectivity probe via proxy: connected=True after 1 request(s)`、`main menu scene loaded` 及 100+ 条 `Chinese card image loaded`（同时验证了卡图替换在真实界面加载中生效）。
- **卡图（卡面图片）中文化（v0.3.0）**：新增 `src/PTCGL.CardDatabase/CardImageHooks.cs`，Patch `AssetBundleManager.DownloadOrLoadFromCacheBundle`，
  对英文卡图包（`<系列>_en_<编号>[_t]`）从 Quaxly 兼容清单服务器（默认 `https://p-locale.mivm.cn/windows/manifest.json`）下载中文卡图包，
  按清单 `bundles.hash`（MD5 前 8 字节 base64url）校验后缓存到 `cards-cache/<包名>.bundle` 并交给游戏；失败时回退原英文加载流程
  （通过临时卸载/重挂前缀避免递归调用，并修复 `AssetBundleObject.CancelRestCall` 对空 worker 的空引用）。
  新增配置 `[CardImages] EnableCardImageLocalization`、`CardImageManifestUrl` 与诊断项 `Diagnostics.CardImageSelfTestBundle`。
  实测（游戏 1.45.1）：清单 31,932 个卡包；`me1_en_076`（Riolu ME1 076/132）下载 150,990 字节、哈希一致、`AssetBundle` 加载成功含 7 个资源；
  通过游戏 `LoadAssetBundle` 实测中文替换（7 资源）、空清单回退英文（4 资源）与本地缓存加载三条路径均通过。
- **卡牌名称 100% 补译**：新增 `translations/zh-CN/cards_supplement.json`，补齐全部 211 条缺失卡名（覆盖 215 个 archetype）；
  新工具 `tools-extract/extract_untranslated_cards.mjs`（缺口提取 → `build/untranslated/cards_worklist.json`）与
  `tools-extract/merge_card_supplement.mjs`（补充词典合并 + 记号校验 + 更新 manifest）。`cards.json` 现含 10,366 个 archetype。
  新增人类角色暂无官方简中名者采用暂定音译。

### 变更

- `Plugin.Awake`：`disabled` 标记检查提前到代理设置之前——禁用/原版模式下插件不再设置代理、不加载词典/字体、不打补丁。
- 管理器/脚本共用同一套原版切换语义：`disabled` 标记 = 原版；`完整卸载` 仅移除带本 Mod 标记的 BepInEx。

### 待办

- 招式名（3,956 条唯一）与招式/卡牌效果（3,465 条唯一）分批翻译；
- C# 版 `tools/ExtractText` / `CompareDatabase` / `ValidateTranslation` 与完整 Updater 差异报告；
- 卡图替换已完成真实游戏加载验证（v0.3.1 启动进入主菜单时加载 107 个中文卡图包）；可见桌面环境下的卡组界面人工截图验收仍待补。

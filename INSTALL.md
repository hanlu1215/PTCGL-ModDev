# 安装与配置说明

## 1. 环境要求

- Windows 10/11 x64
- 已安装 Pokémon TCG Live 1.45.x（Mono / Unity 6000.3.5f2）。如游戏升级为 IL2CPP 或大版本结构变化，需要重新验证补丁目标。
- 默认安装目录：`%USERPROFILE%\The Pokémon Company International\Pokémon Trading Card Game Live`
  （如路径不同，脚本均支持 `-GameDir "..."` 参数）。

## 2. 客户端管理器（推荐日常使用）

解压唯一的绿色客户端 `dist\PTCGL.Client-0.5.2.zip` 后，双击 `PTCGL.ClientManager.exe` 或 `启动客户端管理器.cmd`，无需手改文件。
压缩包内附精简版 `用户指引.txt`；完整说明见仓库文档 `docs\CLIENT_USAGE.md`。
完整的客户端使用说明（两种模式、卡图资源切换、测试卡组 AI、命令行、故障排查）见 [docs/CLIENT_USAGE.md](docs/CLIENT_USAGE.md)。
客户端有两种互斥模式，均可一键安装、一键卸载：

| 模式 | 一键安装 | 一键卸载 |
| --- | --- | --- |
| 模式一：仅汉化 + 代理（官方服务器） | 安装 / 更新 BepInEx 与汉化插件，写入代理配置，移除私服桥接 | 删除汉化插件与配置；若没有其他 BepInEx 插件，同时移除管理器安装的 BepInEx，恢复官方原版 |
| 模式二：汉化 + 自建私服（Docker 服务端） | 安装 / 更新 BepInEx、汉化插件与 LanBridge，写入服务器地址并关闭代理 | 删除私服桥接、汉化插件与配置；若没有其他 BepInEx 插件，同时移除管理器安装的 BepInEx |

- 代理设置：模式一中填写代理地址 / 绕过直连（首次默认 `http://127.0.0.1:7890` / `cdn.studio-prod.pokemon.com`）；可点“仅保存代理设置”。
- 私服地址：模式二中填写并点“保存地址”，保存在 exe 同目录 `settings.ini`，并同步写入 `BepInEx/config/ptcgl.lan.bridge.cfg`（重启游戏生效）。
  默认服务器 `http://192.168.100.107:19240/services.json`；NAS 私服 `https://<NAS-IP>:8443/services.json`。
- 卡图资源（模式二）：选择“离线（局域网）”使用私服镜像中文卡图（配合离线资源包可完全断网），选择“在线（互联网）”使用
  `https://p-locale.mivm.cn/windows/manifest.json`；切换后重启游戏生效。
- 测试卡组 AI（v0.5.1）：服务端每次从 43 套当前强势 / 官方 60 张卡组中随机选取 AI 卡组；客户端 `LanBridge` 会优化 AI
  的手牌顺序、首发选择、招式选择与每回合操作次数，目标方法不匹配时自动回退原始 AI。
- 底部“彻底恢复官方原版”删除游戏根目录全部 BepInEx 注入文件与插件，不删除游戏本体文件。
- 设置与备份全部保存在 exe 同目录，绿色便携，不写注册表。

命令行也可调用（便于自动化 / 脚本）：

```powershell
.\PTCGL.ClientManager.exe --status
.\PTCGL.ClientManager.exe --install-localization http://127.0.0.1:7890 cdn.studio-prod.pokemon.com
.\PTCGL.ClientManager.exe --uninstall-localization
.\PTCGL.ClientManager.exe --install-private https://192.168.1.10:8443/services.json [offline|online]
.\PTCGL.ClientManager.exe --uninstall-private
.\PTCGL.ClientManager.exe --set-server https://192.168.1.10:8443/services.json
.\PTCGL.ClientManager.exe --set-card-source offline
.\PTCGL.ClientManager.exe --install-cert
.\PTCGL.ClientManager.exe --restore-official
```

旧别名 `--install` / `--uninstall` 等价于模式一的安装 / 卸载。游戏运行时管理器会拒绝安装 / 卸载（请先完全关闭游戏）。

## 3. 手动安装（脚本）

1. 构建插件（首次已构建可跳过）：

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\build.ps1
   ```

   构建脚本使用 Visual Studio 2022 自带的 Roslyn `csc.exe` 与 `.tools\netstandard-ref` 引用程序集，无需 .NET SDK。
   若在新机器上构建：把 `NETStandard.Library.Ref 2.1.0` 解压到 `.tools\netstandard-ref\`，把
   `BepInEx_win_x64_5.4.23.6.zip` 解压到 `.tools\bepinex\unpacked\` 即可。

2. 关闭游戏，执行安装：

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts\install.ps1
   ```

   安装脚本会：
   - 检测游戏目录与 Mono 运行时；
   - 若未安装 BepInEx，则把 `.tools\bepinex\unpacked\` 中的 BepInEx 5.4.23.6（`winhttp.dll`、`doorstop_config.ini`、
     `.doorstop_version`、`BepInEx\`）复制进游戏目录，并写入 `BepInEx\.installed-by-ptcgl-zh-mod` 标记；
   - 将 `build\out\plugins\PTCGL.ChineseMod\` 复制到 `<游戏目录>\BepInEx\plugins\PTCGL.ChineseMod\`；
   - 任何被覆盖的旧文件会备份到 `build\backups\<时间戳>\`；**不会修改** `Pokemon TCG Live.exe`、`UnityPlayer.dll` 或 `*_Data` 下的任何原始文件。

3. 正常启动游戏（不要经由 Quaxly 启动器启动：两套注入宿主同时运行可能互相干扰）。
   检查日志 `<游戏目录>\BepInEx\LogOutput.log`，应包含：

   ```text
   [Info   :PTCGL Simplified Chinese Mod] [zh-CN] Patched LocalizationManager.ReplaceLocTable
   [Info   :PTCGL Simplified Chinese Mod] [zh-CN] Patched StartupLocalization.GetString
   [Info   :PTCGL Simplified Chinese Mod] [zh-CN] Patched LanguageSelect.Initialize
   [Info   :PTCGL Simplified Chinese Mod] [zh-CN] Patched BytesCardDataTableProvider.GetCardDataTable
   [Info   :PTCGL Simplified Chinese Mod] [zh-CN] Chinese font bundle loaded; ...
   [Info   :PTCGL Simplified Chinese Mod] [zh-CN] Font gate: Chinese font available; UI and card translations enabled.
   [Info   :PTCGL Simplified Chinese Mod] [zh-CN] Localization table overlaid: 6502 translated, ...
   ```

## 4. 配置项（`<游戏目录>\BepInEx\config\ptcgl.zh-cn.mod.cfg`）

| 节 / 键 | 默认值 | 说明 |
| --- | --- | --- |
| `General.EnableUiLocalization` | `true` | 是否启用界面/启动页文本汉化 |
| `General.EnableCardLocalization` | `true` | 是否启用卡牌数据库文本汉化 |
| `Diagnostics.LogUntranslatedText` | `true` | 是否导出 `untranslated/ui_untranslated.json` 与 `ui_token_mismatch.json` |
| `Network.ProxyUrl` | 空（管理器首次安装默认写入 `http://127.0.0.1:7890`） | 仅对游戏进程生效的 HTTP 代理（不带协议时按 `http://` 处理；支持 http/https/socks5 前缀）。留空关闭代理；修改后需重启游戏 |
| `Network.NoProxy` | 空（管理器首次安装默认写入 `cdn.studio-prod.pokemon.com`） | 逗号分隔的绕过代理直连域名列表（默认已含 CDN，无需额外配置） |
| `CardImages.EnableCardImageLocalization` | `true` | 是否用中文卡图资源包替换英文卡面（失败/缺包时自动回退英文卡图）。设为 `false` 保留英文卡面 |
| `CardImages.CardImageManifestUrl` | `https://p-locale.mivm.cn/windows/manifest.json` | Quaxly.Localization 兼容清单服务器（或 NAS/自建镜像）的 Windows 平台 `manifest.json` 地址；清单 `bundles.hash`/`bundles.content` 格式，卡图包地址为 `<清单目录>/<content>/<包名>` |
| `Diagnostics.CardImageSelfTestBundle` | 空 | 仅诊断用：填入包名（如 `me1_en_076`）时启动后自动走一遍清单下载/哈希校验/加载，并在日志输出结果 |

代理只作用于当前游戏进程，不修改系统代理设置，也不改变游戏网络协议。为覆盖游戏使用的全部网络栈，启用代理时会：

- 设置环境变量 `HTTP_PROXY`/`HTTPS_PROXY`/`ALL_PROXY`/`NO_PROXY`（大小写）以及 Unity 原生的 `UNITY_PROXYSERVER`/`UNITY_NOPROXY`（UnityWebRequest/curl 读取）；
- 设置 `WebRequest.DefaultWebProxy` 并 Patch `HttpWebRequest.GetServicePoint`，让 Mono `HttpWebRequest`/`HttpClient` 强制使用代理；
- Patch Mono `System.Net.WebSockets.WebSocketHandle.ConnectSocketAsync`，让 `ClientWebSocket` 通过代理建立 HTTP CONNECT 隧道（环境变量对 WebSocket 无效，这是此前“开 TUN 能进、仅挂 7890 失败”的关键缺口）；
- 代理模式下把启动连通性探针（`NetworkHandler.CheckInternetConnection`，原超时 5 秒 × 3 个地址）的单次超时放宽为 15 秒，仍向同一地址发真实请求；因为经本地代理转发到远端节点时首个请求可能超过 5 秒，原逻辑会误报“找不到网络连接”（错误码 10011，15/61）。

### 代理排障（实测经验）

游戏启动加载阶段会访问这些域名：

- 网络连通性检查：`www.gstatic.com`、`www.google.com`
- 游戏站点：`www.pokemon.com`、`access.pokemon.com`、`me.pokemon.com`
- 内容 CDN：`cdn.studio-prod.pokemon.com`（15/61 步加载资源）
- 游戏 API：`*.studio-prod.pokemon.com`

排查命令（PowerShell/CMD）：

```powershell
curl.exe -x http://127.0.0.1:7890 -o NUL -w "%{http_code} %{time_total}`n" https://cdn.studio-prod.pokemon.com
curl.exe -x http://127.0.0.1:7890 -o NUL -w "%{http_code} %{time_total}`n" https://www.google.com/generate_204
curl.exe -x http://127.0.0.1:7890 -o NUL -w "%{http_code} %{time_total}`n" https://access.pokemon.com
```

- 在 Clash Verge 等工具中确认 `DOMAIN-SUFFIX,pokemon.com`、`DOMAIN-SUFFIX,google.com`、`DOMAIN-SUFFIX,gstatic.com`
  走可用代理节点；或在插件配置中把 `NoProxy` 设为超时的域名（如 `cdn.studio-prod.pokemon.com`，实测直连正常）。
- 若在 10/61 报“找不到网络连接”，说明连通性检查（`www.google.com` / `www.gstatic.com`）未通过：让这两个域名走代理。
- 若在 15/61 报错误 10011：这是启动连通性探针（`www.gstatic.com` / `www.google.com` / `www.pokemon.com/us`，单次 5 秒）全部超时后的“找不到网络连接”弹窗。v0.3.1 起代理模式下超时放宽到 15 秒，并补齐了 WebSocket/HttpWebRequest/UNITY_PROXYSERVER 的代理覆盖；若仍出现，检查日志中的 `Connectivity probe`、`Patched WebSocketHandle` 行，并测试 `curl.exe -x http://127.0.0.1:7890 --max-time 15 http://www.gstatic.com` 是否稳定返回。
- 本机实测（Clash Verge，TUN 关闭，仅 7890 端口）：v0.3.0 及之前会卡在 15/61（3 个 `Curl error 28` 超时）；v0.3.1 可正常进入主菜单并加载中文卡图（日志 `Connectivity probe via proxy: connected=True`、`main menu scene loaded`、`Chinese card image loaded`）。
- 小天冠山加速器（QuaxlyTCG）的做法及与本插件的对比见 [reports/quaxly_accelerator_analysis.md](reports/quaxly_accelerator_analysis.md)。
- 游戏加载较慢属于正常现象（缓存冷启动可能 2–4 分钟），重试（Retry）后补丁与译文仍保持生效。

## 5. 诊断与导出文件

- `BepInEx\plugins\PTCGL.ChineseMod\untranslated\ui_untranslated.json`：当前文本表中没有译文的 key → 英文原文。
- `untranslated\ui_token_mismatch.json`：有译文但 `{…}`/标签/`[…]` 等格式记号与英文不一致而被迫保留英文的 key。
- `state\version-state.json`：上次运行的游戏/Unity/插件/词典版本。

## 6. 禁用 / 卸载

- 临时禁用：在 `BepInEx\plugins\PTCGL.ChineseMod\` 下新建空文件 `disabled`，或在配置中关闭两个 `Enable*Localization`。
- 卸载：

  ```powershell
  powershell -ExecutionPolicy Bypass -File scripts\uninstall.ps1
  ```

  默认移除插件目录并仅移除由本 Mod 安装的 BepInEx 文件（依赖标记文件）；若 BepInEx 是你自行安装的，脚本不会删除它。
  可用 `-KeepBepInEx` 仅移除插件。

## 7. 自定义字体 / 词典

- 字体：设置环境变量 `PTCGL_ZH_CN_FONT_BUNDLE=<字体包绝对路径>`（包内需含 `Regular`、`Medium`、`Bold` 三个 `TMP_FontAsset`）。
- 词典：直接编辑 `BepInEx\plugins\PTCGL.ChineseMod\translations\zh-CN\ui.json` / `cards.json` 后重启游戏；
  `cards.json` 顶层键为十进制 `archetypeID`，字段名与卡表列名一致（`EN Card Name`、`EN Attack Name`、`EN Attack Name 2..4`、
  `EN Attack Text`、`EN Attack Text 2..4`、`extraSearchText`、`evolvesInto`）。

## 8. 常见问题

- **启动后没有日志 / BepInEx 未加载**：确认 `winhttp.dll`、`doorstop_config.ini` 位于游戏 exe 同目录且 BepInEx 未被其他宿主覆盖。
- **界面全英文**：检查日志是否有 `Font gate: no usable Chinese font`（字体包缺失/损坏会整体停用文本汉化）或 `disabled` 文件。
- **日志出现 `Illegal byte sequence`**：安装路径含非 ASCII 字符（`Pokémon`）时 Harmony 需要 `AssemblyName.Create` 修复，本插件已内置；
  若自行组合其他插件仍报错，可参考 `src/PTCGL.Core/AssemblyNameFix.cs`。
- **点击重试后变英文**：v0.2.0 已修复（旧版在 `OnDestroy` 撤销 Harmony 补丁，`RestartProject` 销毁插件对象后补丁全部失效）。
- **卡牌还是英文**：文本类信息（卡名/招式/效果/详情/对局文字）来自卡牌数据库，已汉化的部分为中文，未翻译的新卡或旧数据缺口保持英文；
  卡面图片（位图）由 `[CardImages]` 功能替换为中文卡图：首次打开卡组/收藏/对战时插件会下载一次清单（约 1.2 MB）与所需卡图包（每包约 100–200 KB），
  缓存于 `BepInEx\plugins\PTCGL.ChineseMod\cards-cache\`，之后直接读缓存。若卡面仍为英文，检查日志中是否有 `Card image manifest loaded`、
  `Chinese card image loaded: <包名>`；常见原因是清单服务器不可达、代理拦截了 `p-locale.mivm.cn`，或该卡所属新系列尚未收录于清单（自动回退英文）。
  可将 `CardImageManifestUrl` 改为 NAS 上的同格式清单镜像，或将 `EnableCardImageLocalization` 设为 `false` 关闭卡图替换。

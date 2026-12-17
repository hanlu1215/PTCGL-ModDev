# 构建报告

- 构建时间：2026-12-16（最终版 v0.2.0 于 21:11 重新构建）
- 构建主机：Windows 11 Pro 10.0.26300 x64，未安装 .NET SDK（仅有 .NET 6/8 运行时）
- 编译器：Visual Studio 2022 Community 自带 Roslyn `csc.exe` 4.14.0（`C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe`）
- 目标框架：`netstandard2.1`（引用程序集来自 NuGet `NETStandard.Library.Ref 2.1.0`，位于 `.tools/netstandard-ref/`）
- 构建命令：`powershell -ExecutionPolicy Bypass -File scripts\build.ps1`
- 构建脚本：`scripts/build.ps1`（自动发现游戏目录、csc、BepInEx 核心程序集；`-csc` RSP 生成于 `build/obj/`）

## 编译单元与结果

| 程序集 | 源文件数 | 大小 | 状态 |
| --- | --- | --- | --- |
| `PTCGL.Core.dll` | 11（含 `AssemblyNameFix`、`ProxyConfig`、`TextTokens`、`UiTranslations`、`CardTranslations`、`CardFieldMap`、`TranslationStore`、`UntranslatedCollector`、`ModPaths`、`Models`、`GameInfo`） | 约 27 KB | 成功，0 错误 |
| `PTCGL.Localization.dll` | 12（`LocalizationState`、`LocalizationHooks`、`LocTableOverlay`、`StartupTextSelector`、`BuiltInStartupTexts`、`SpecialTexts`、`GameLanguage`、`Fonts/*`） | 约 30 KB | 成功，0 错误 |
| `PTCGL.CardDatabase.dll` | 2（`CardTableTranslator`、`CardDatabaseHooks`） | 约 13 KB | 成功，0 错误 |
| `PTCGL.Updater.dll` | 1（`VersionReporter`） | 约 7 KB | 成功，0 错误 |
| `PTCGL.Plugin.dll` | 1（BepInEx 入口 `Plugin.cs`，v0.2.0） | 约 12 KB | 成功，0 错误 |

编译期引用：BepInEx 5.4.23.6 `BepInEx.dll`、`0Harmony.dll`（来自 `.tools/bepinex/unpacked/BepInEx/core`）；
游戏 `Pokemon TCG Live_Data/Managed/` 下 `Newtonsoft.Json.dll`、`UnityEngine.dll`、`UnityEngine.CoreModule.dll`、
`UnityEngine.AssetBundleModule.dll`、`UnityEngine.UI.dll`、`Unity.TextMeshPro.dll`、`TPCILocalization.dll`、
`TPCI.RainierClient.dll`、`CardDatabase.DataAccess.dll`（全部 `Private=False`，运行期使用游戏自带程序集）。
所有第三方依赖均为编译期引用，未复制进插件目录。

说明：构建过程中发现并修正的问题：
1. RSP 中需把源文件以位置参数而非 `-r:` 传入（首版误把源文件当引用导致空 DLL）；
2. `Unity.TextMeshPro` 的 `TMP_Text` 继承自 `UnityEngine.UI.MaskableGraphic`，需额外引用 `UnityEngine.UI.dll`；
3. `PTCGL.Plugin` 引用 BepInEx 的 `BaseUnityPlugin`/`MonoBehaviour` 需额外引用游戏 `UnityEngine.dll` 门面程序集；
4. 构建脚本源文件枚举需递归包含 `Fonts/` 子目录。

## 构建产物（`build/out/plugins/PTCGL.ChineseMod/`）

```text
PTCGL.Core.dll / .pdb
PTCGL.Localization.dll / .pdb
PTCGL.CardDatabase.dll / .pdb
PTCGL.Updater.dll / .pdb
PTCGL.Plugin.dll / .pdb
LICENSE
THIRD-PARTY-NOTICES.md
licenses/Apache-2.0.txt
translations/zh-CN/ui.json          (464,628 B, 6,555 条)
translations/zh-CN/cards.json       (4,904,579 B, 10,246 个 archetype / 164,237 个字段)
translations/zh-CN/dictionary.json  (1,959 条物种术语)
translations/zh-CN/manifest.json
translations/zh-CN/fonts/quaxly-localization-fonts.bundle (34,048,420 B)
translations/zh-CN/fonts/OFL-LICENSE.txt
translations/zh-CN/fonts/README.md
```

## 安装产物（游戏目录）

- `<游戏目录>/winhttp.dll`、`doorstop_config.ini`、`.doorstop_version`、`BepInEx/`（BepInEx 5.4.23.6，Doorstop 4.6.0，仅首次安装）；
- `<游戏目录>/BepInEx/plugins/PTCGL.ChineseMod/`（上表全部文件）；
- 原始游戏文件基线：`reports/game_manifest_before_install.json`（482 个文件 SHA-256）。
  安装后比对：`Pokemon TCG Live.exe`、`UnityPlayer.dll` 及 `Pokemon TCG Live_Data/` 下文件哈希与基线一致（未改动原始文件）。
  新增文件均为 BepInEx 运行时与插件目录；卸载脚本按标记文件精确移除。

## SDK 风格工程

`src/*/*.csproj` 为 SDK 风格 `netstandard2.1` 工程，引用路径由 `src/Directory.Build.props` 的
`GameManagedDir` / `BepInExCoreDir` 属性控制（可用环境变量或 `-p:` 覆盖）。在安装有 .NET SDK 的机器上可直接
`dotnet build src/PTCGL.Plugin/PTCGL.Plugin.csproj -c Release`；本机因无 .NET SDK，实际构建走 Roslyn `csc.exe` 路径
（`scripts/build.ps1`），两者源文件与引用一致。

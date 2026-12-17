# Third-Party Notices / 第三方声明

本项目源码与翻译数据整体以 **GNU GPL v3.0** 发布（见根目录 `LICENSE`）。以下组件/数据的权利归各自作者所有，并按下列许可使用。

## 1. 翻译数据来源（GPL-3.0）

- **Hill-98/ptcg-live-zh-mod** — https://github.com/Hill-98/ptcg-live-zh-mod
  - 许可证：GNU General Public License v3.0
  - 复用内容：`text_zh-CN/all.json`、`text_zh-CN/startup.json`、`databases_zh-CN/names.json`、
    `databases_zh-CN/attks-name.json`、`databases_zh-CN/attks-text.json`、`dictionary.json`。
  - 已通过开发期脚本将原本按英文 MD5 哈希索引的卡牌译文重新映射为按游戏稳定 `archetypeID` 索引的字段表
    （`translations/zh-CN/cards.json`），界面文本保持稳定 locId 键（`translations/zh-CN/ui.json`）。
  - 原项目翻译贡献者（按其仓库 README，排名不分先后）：jojo552、lieyanzu、nanamiMora、ikun514、Xin Gao、
    ZhengHong187、yumoweishi、back2zero、liuyueyuren、Gezelli-z、camillaine、TXFShenOwO、Fang、ResazurinChan、
    SomnusJ、NaMeless-0000、XanSpectre、0.6、Zorisu、taylorsix、xiaobai22331、tianxua、Mifa17、Myosotis1024、
    cheKnowYoung、B站实况游戏的狐狸 (damaomao2)、ChpyX2。

## 2. 代码与方案参考（Apache-2.0）

- **Quaxly 开源项目组** — https://git.192168066.xyz/Quaxly
  - `Quaxly.Localization`（汉化模组，Apache-2.0）
  - `Quaxly.DesktopHost`（插件宿主，Apache-2.0；其中 `MonoCodeBasePatch` 与本项目的 `AssemblyNameFix` 思路一致）
  - 许可证全文：`licenses/Apache-2.0.txt`
  - 本项目参考/移植的要点（均按 Apache-2.0 要求注明来源并随附许可证）：
    - 通过 `LocalizationManager.ReplaceLocTable` Postfix 将译文覆写进游戏文本表，而不是拦截每次 `TryGetString`；
    - `LocalizationData.LocTable` 索引器 setter 对已有键抛异常，写入须使用 `AddOrReplace`；
    - `StartupLocalization` 内置文本表需用 Postfix 替换返回值，并以“字体可用”为门控；
    - TMP 中文字体包（Regular/Medium/Bold 三个 `TMP_FontAsset`）加载与 fallback 挂接策略、Akko 字体名到字重的映射表；
    - `TextTokens` 格式记号校验、`LocTableOverlay`、`StartupTextSelector`、`SpecialTexts`（`settings_en` → 简体中文）、
      `BuiltInStartupTexts`（47 条启动页内置译文）、`CardFieldMap` / `CardTableTranslator`（按 `archetypeID` 改写
      `BytesCardDataTableProvider.GetCardDataTable` 返回的 `DataTable`，保护 `union_function` 等值）；
    - 对游戏 1.45.x 的补丁目标与运行流程证据（`Quaxly.Localization/docs/*.md`）。
  - 本项目中的相关源文件已在文件头注明“Ported from Quaxly.Localization (Apache-2.0)”。

## 3. 字体资源（SIL OFL-1.1）

- `translations/zh-CN/fonts/quaxly-localization-fonts.bundle`（34,048,420 字节，SHA-256
  `a442eed9daef6746584c3ed1e64f9dbf0c816fd52a80de82d94b552e66ecc97d`）
  - 来源：本机已安装的 Quaxly TCG（`resources/Unity.Font/quaxly-localization-fonts.bundle`），由
    Quaxly.Localization `FontBuilder`（Unity 6000.3.5f2）使用 Noto Sans CJK SC 的 Regular / Medium / Bold
    三个字重烘焙而成的静态 TMP 字体 AssetBundle，内含 `Regular`、`Medium`、`Bold` 三个 `TMP_FontAsset`。
  - 字体许可：SIL Open Font License 1.1（见 `translations/zh-CN/fonts/OFL-LICENSE.txt`）。
  - 运行期可通过环境变量 `PTCGL_ZH_CN_FONT_BUNDLE` 指向自定义字体包（同为三个资产名的 TMP 字体包）替换。

## 4. 运行时框架

- **BepInEx 5.4.23.6**（LGPL-2.1）— https://github.com/BepInEx/BepInEx
  - 以未修改的官方发行包形式由 `scripts/install.ps1` 部署（`.tools/bepinex/` 仅存放下载的原始 zip 与解压内容）。
- **HarmonyX**（MIT，随 BepInEx 分发）— https://github.com/BepInEx/HarmonyX
- **Newtonsoft.Json**（MIT）— 使用游戏自带程序集，未随本项目分发。
- **NETStandard.Library.Ref 2.1.0**（MIT，仅构建期引用程序集，位于 `.tools/`，未随插件分发）。

## 5. 商标声明

Pokémon、Pokémon Trading Card Game 及相关商标归 The Pokémon Company、Nintendo、Game Freak、Creatures 所有。
本项目为非官方爱好者汉化项目，与上述公司无关；请遵守游戏用户协议，自行评估使用 Mod 的风险。

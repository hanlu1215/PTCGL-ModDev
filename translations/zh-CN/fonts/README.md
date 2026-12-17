# 中文字体资源

本目录为插件运行期加载的 TMP 中文字体包（字体门控：字体包不可用时，插件不应用任何文本汉化，游戏保持英文，不会出现方框或空白文字）。

| 文件 | 说明 |
| --- | --- |
| `quaxly-localization-fonts.bundle` | Unity 6000.3.5f2 打包的 TMP 静态字体 AssetBundle，包含 `Regular`、`Medium`、`Bold` 三个 `TMP_FontAsset`（Noto Sans CJK SC 三字重，每字重 2 页 4096×4096 Alpha8 图集） |
| `OFL-LICENSE.txt` | 字体使用的 SIL Open Font License 1.1 全文 |

来源与许可：

- 字体包由 Quaxly.Localization 的 `FontBuilder`（Apache-2.0，https://git.192168066.xyz/Quaxly/Quaxly.Localization）用 Unity 6000.3.5f2 构建，
  本仓库复制自本机 Quaxly TCG 安装目录 `resources/Unity.Font/`。
- 字体本身为 Noto Sans CJK SC，SIL OFL 1.1。
- 详情见根目录 `THIRD-PARTY-NOTICES.md`。

运行期加载逻辑（`src/PTCGL.Localization/Fonts/FontInstaller.cs`）：

1. 首个场景加载时 `AssetBundle.LoadFromFile` 读取字体包，取 `Regular`、`Medium`、`Bold` 三个资产，缺任一则判为不可用并卸载。
2. `Medium` 追加到 `TMP_Settings.fallbackFontAssets`（所有 TMP 组件的全局回退，按组件材质模板复制材质，保留描边/阴影等 preset）。
3. 按 `FontWeightMap` 把对应字重追加到已加载的 Akko 字体资产的 `fallbackFontAssetTable`；场景加载后与每 5 秒扫描新载入的字体资产并补挂。
4. 环境变量 `PTCGL_ZH_CN_FONT_BUNDLE` 可指定绝对路径的自定义字体包覆盖默认位置（换字体无需改插件目录）。

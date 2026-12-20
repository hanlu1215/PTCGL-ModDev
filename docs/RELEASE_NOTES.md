# 发行说明 · v0.5.2（2026-12-20）

本版本修复了卡组编辑中**基本能量被限制为 4 张**的问题，并将客户端压缩包精简为仅包含运行文件、精简用户指引和许可文件。

## 兼容版本

- 游戏：Pokémon TCG Live Windows 版 `1.45.1.1340455`（Unity `6000.3.5f2` / Mono）
- 服务端：Docker 镜像 `ghcr.io/hanlu1215/ptcgl-lan-server:latest`
- 跨版本兼容性与游戏更新处理见 [ptcgl-lan-server/README.md](../ptcgl-lan-server/README.md#游戏本体更新后的兼容性与处理)。

## 发布产物

| 产物 | 位置 | 校验值 |
| --- | --- | --- |
| Windows 绿色客户端 | `dist/PTCGL.Client-0.5.2.zip` | 同目录 `PTCGL.Client-0.5.2.zip.sha256` |
| 离线资源包 · 核心 | `dist/ptcgl-offline-pack-core.zip`（约 1.3 GB） | `d68d21d3d8169a7680df551c1f64f6c8380e684b7e57be96b922f11a8ef154ac` |
| 离线资源包 · 中文卡图 | `dist/ptcgl-offline-pack-card-images.zip`（约 2.9 GB） | `138ab2d87d5fc17b41aeb8f8e5a6c81c0e1add00fbdc99eb4988f3adb1a7f53b` |
| 服务端 Docker 镜像 | `ghcr.io/hanlu1215/ptcgl-lan-server:latest` | 由 GitHub Actions 构建发布 |
| 服务端 Compose 文件 | `ptcgl-lan-server/docker-compose.yml` | — |

> 客户端压缩包的 SHA-256 记录在同目录 `.zip.sha256` 文件及 GitHub Release 附件中。

## v0.5.2 更新

### 1. 修复基本能量 4 张限制

- 原因：`LanBridge` 为通行证 G 标卡牌补充标准赛制校验数据时，把全部 G 标卡（包括 G 标基本能量）都加入了
  `MoreThanFourOfSameCard`（同名卡最多 4 张）规则的校验集合。
- 修复：识别 `CardDataRow.IsBasicEnergy()`（并以卡牌格式标记 `R` 兜底），仅将**非基本能量的 G 标卡**加入
  4 张限制规则；基本能量仍正常计入卡组总张数（60 张）、格式合法性与基础宝可梦校验。
- 特殊能量仍按规则受同名最多 4 张限制。

### 2. 精简客户端发布包并加入《用户指引》

- 客户端压缩包根目录新增精简版 `用户指引.txt`：解压、关闭游戏、两种模式安装、HTTPS 证书、卡图资源选择、
  启动游戏、卸载 / 恢复官方原版及常见提示，内容简洁明了。
- 客户端压缩包不再包含 `README`、`INSTALL`、`CHANGELOG`、`CLIENT_USAGE`、`RELEASE_NOTES` 等开发文档；
  仅保留运行文件、`用户指引.txt`、`LICENSE`、`THIRD-PARTY-NOTICES.md` 与 `licenses/` 许可文件。
- 完整服务端部署指南与客户端详细说明保留在代码仓库中，用于部署与维护。

### 3. 版本与重建

- 客户端管理器版本号更新为 `0.5.2`。
- 重新构建 `PTCGL.LanBridge.dll`、`PTCGL.ClientManager.exe` 并打包 `dist/PTCGL.Client-0.5.2.zip`。

## 客户端压缩包内容

```text
PTCGL.Client-0.5.2/
├── PTCGL.ClientManager.exe
├── 启动客户端管理器.cmd
├── 用户指引.txt
├── payload/
│   ├── bepinex/
│   ├── certs/                  # 随包 HTTPS 测试证书（如有）
│   └── plugins/
│       ├── PTCGL.ChineseMod/
│       └── LanBridge/
├── LICENSE
├── THIRD-PARTY-NOTICES.md
└── licenses/
```

## 升级步骤

1. 关闭 `Pokemon TCG Live` 与旧的管理器窗口。
2. 解压 `PTCGL.Client-0.5.2.zip` 到新目录；可把旧目录 `settings.ini` 复制到新目录以保留服务器 / 代理 / 卡图设置。
3. 打开 `PTCGL.ClientManager.exe`，按需点击 **一键安装：汉化 + 代理** 或 **一键安装：汉化 + 私服**。
4. 启动游戏后检查卡组编辑：基本能量可正常加入超过 4 张且不再报“超过 4 张”错误。

服务端无本次相关改动，`latest` 镜像继续使用 v0.5.1 发布的版本即可（包含随机 43 套强势 AI 卡组）。

## 历史版本 v0.5.1

- 测试卡组 AI 每次从 43 套当前强势 / 官方 60 张卡组中随机选择一套；
- 客户端 `OfflineAiTuning` 增强内置 AI：手牌顺序、首发选择、最高伤害攻击、每回合操作上限 10 → 28；
- 服务端自动测试 20 项通过。

## 已知限制

- 离线 AI 仍基于游戏内置简化逻辑；增强后的难度高于原版，但不等于人类或天梯对手强度。
- 未挂载 `rainier-data` 时部分训练家卡、特性与特殊状态仍使用简化实现；挂载完整 `rainier-data` 与 `managed` 后使用真实规则数据。
- 界面与卡牌文本仍有缺译（保留英文）。
- 本项目为非官方第三方 Mod 与自建局域网服务，可能违反游戏用户协议；账号风险请自行评估，请支持正版游戏。

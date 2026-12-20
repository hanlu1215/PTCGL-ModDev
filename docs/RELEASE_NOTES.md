# 发行说明 · v0.5.1（2026-12-20）

本版本整理了完整的发布文档，并更新了“测试卡组”单机 AI：**每局随机使用当前强势 / 官方卡组**，同时由客户端插件**提高 AI 出牌难度**。

## 兼容版本

- 游戏：Pokémon TCG Live Windows 版 `1.45.1.1340455`（Unity `6000.3.5f2` / Mono）
- 服务端：Docker 镜像 `ghcr.io/hanlu1215/ptcgl-lan-server:latest`（Node.js 服务端 + Quaxly.Party 对局引擎）
- 跨版本兼容性说明与升级后验证流程见 [ptcgl-lan-server/README.md](../ptcgl-lan-server/README.md#游戏本体更新后的兼容性与处理)。

## 发布产物

| 产物 | 位置 | 校验值 |
| --- | --- | --- |
| Windows 绿色客户端 | `dist/PTCGL.Client-0.5.1.zip` | 同目录 `PTCGL.Client-0.5.1.zip.sha256` |
| 离线资源包 · 核心 | `dist/ptcgl-offline-pack-core.zip`（约 1.3 GB） | `d68d21d3d8169a7680df551c1f64f6c8380e684b7e57be96b922f11a8ef154ac` |
| 离线资源包 · 中文卡图 | `dist/ptcgl-offline-pack-card-images.zip`（约 2.9 GB） | `138ab2d87d5fc17b41aeb8f8e5a6c81c0e1add00fbdc99eb4988f3adb1a7f53b` |
| 服务端 Docker 镜像 | `ghcr.io/hanlu1215/ptcgl-lan-server:latest` | 由 GitHub Actions 构建发布 |
| 服务端 Compose 文件 | `ptcgl-lan-server/docker-compose.yml` | — |

> 发布目录中的离线资源包校验值也记录在 `dist/ptcgl-offline-pack.sha256`。
> 客户端压缩包的 SHA-256 与 `.zip.sha256` 文件内容一致，发布 / 上传后请用该文件校验。

## 本版本更新

### 1. 测试卡组 AI 卡组随机化与强势卡组池（服务端）

- 服务端不再固定复用第一套 `ai-decks`，而是在每次 `offline-get-ai-customizations` 请求时，从 43 套 60 张卡组中随机选择：
  - 14 套官方 AI 卡组（`ai-decks_0.0`，含 Dragapult ex、Mega Charizard X、Mega Lucario 等）；
  - 6 套当前对战卡组（`me-battle-decks_0.0`）；
  - 20 套当前对战通行证 / 赛事卡组（ME1–ME6、Mega Rayquaza、Mega Malamar、Mew ex、Sylveon ex、Zekrom ex、Reshiram ex、WCS Jellicent ex 等）；
  - 3 套经典 SV 卡组（Gardevoir ex、Charizard ex、Dragapult ex）。
- 服务端会校验每套卡组合计 60 张、按卡组 ID 去重，并在配置缺失时回退到保底卡组以避免对局无法开始。
- 日志输出：`AI deck pool built: 43 strong decks`、`AI test-deck selected random deck: <deckId> (pool=43)`。
- 自动测试新增随机卡组覆盖（200 次请求，校验 60 张、至少 5 套不同卡组且包含当前 ME6 强势卡组），服务端共 20 项测试全部通过。

### 2. 离线 AI 难度增强（客户端 `LanBridge`）

新增 `OfflineAiTuning.cs`，使用 Harmony 对游戏内置 `OfflineAI` 做防御式增强：

- 每回合操作上限：由 10 提高到 28（通过 transpiler 改写 `operationMax` 的读取为常量，避免 Mono 对只读字段反射赋值的限制）；
- 手牌顺序：优先使用搜索 / 抽卡 / 能量加速类物品与支援者（如 Buddy-Buddy Poffin、Ultra Ball、Nest Ball、Earthen Vessel 等），Boss's Orders 等留作后手；
- 攻击选择：遍历所有合法招式，按实际伤害与能量消耗评分，优先出最高收益的攻击；
- 首发选择：优先高 HP / 可进化的基础宝可梦，而不是手牌中第一张；
- 所有补丁都带异常保护，目标方法不存在或运行异常时自动回退原始 AI，不影响对局启动。
- 日志：成功时输出 `[lan-ai] offline AI difficulty tuning installed (...)`，失败时输出 `[lan-ai] ...` 警告。

### 3. 文档与发布整理

- 新增 [CLIENT_USAGE.md](CLIENT_USAGE.md)：客户端管理器完整使用说明（两种模式、HTTPS 证书、离线 / 在线卡图来源、
  测试卡组 AI、命令行、配置与日志、升级 / 卸载 / 恢复官方、常见问题）。
- 新增本发行说明 [RELEASE_NOTES.md](RELEASE_NOTES.md)。
- 更新根目录 README、INSTALL、CHANGELOG、`docs/使用说明.txt`、[ptcgl-lan-server/DEPLOY.md](../ptcgl-lan-server/DEPLOY.md)、
  [ptcgl-lan-server/README.md](../ptcgl-lan-server/README.md) 与 [ptcgl-lan-server/client/README.md](../ptcgl-lan-server/client/README.md)，
  统一客户端版本号 `0.5.1`、测试数量与 AI 行为说明。
- 重新打包绿色客户端 `dist/PTCGL.Client-0.5.1.zip`（管理器 `0.5.1` + 最新 `PTCGL.LanBridge.dll` + 全部文档）。

## 升级步骤

### 客户端

1. 关闭 `Pokemon TCG Live` 与旧的管理器窗口。
2. 解压 `PTCGL.Client-0.5.1.zip` 到新目录；如需保留配置，把旧目录的 `settings.ini` 复制到新目录（可选）。
3. 打开新的 `PTCGL.ClientManager.exe`，在模式二确认服务器地址与“卡图资源”，点击 **一键安装：汉化 + 私服**
   （模式一用户点击 **一键安装：汉化 + 代理**）。
4. 启动游戏。首次进入测试卡组对局时，服务端会随机选择一套 AI 卡组；客户端日志应出现
   `[lan-ai] offline AI difficulty tuning installed`。

### 服务端

```bash
cd /srv/ptcgl-lan-server
docker compose pull
docker compose up -d --force-recreate
docker compose logs --tail=100
```

更新前建议按 [DEPLOY.md](../ptcgl-lan-server/DEPLOY.md) 第 9 节备份 `data/`、`.env`、`docker-compose.yml`，
并保留旧镜像备份标签。更新后日志中应出现 `AI deck pool built: 43 strong decks`。

## 验证清单

- [x] 服务端自动测试 `node --test`：20/20 通过（含随机 AI 卡组测试、离线 GameSettings、管理员鉴权等）。
- [x] `PTCGL.LanBridge.dll` 使用 Roslyn 编译通过（含 `OfflineAiTuning` 全部 Harmony 补丁）。
- [x] 客户端 `0.5.1` 管理器编译并打包，`PTCGL.Client-0.5.1.zip` 生成 `.sha256`。
- [x] 离线资源包完整性校验（42,545 项资源与 31,696 个中文卡图哈希，`OFFLINE CONTENT OK`）。
- [ ] 实机对局中 `OfflineAiTuning` 运行时行为（建议在一局测试卡组中确认日志与出牌；若目标方法不匹配会自动回退原始 AI）。

## 已知限制

- 离线 AI 仍基于游戏内置简化逻辑；增强后的难度高于原版，但不等于人类或天梯对手强度。
- 训练家卡、特性与特殊状态的部分效果在未挂载 `rainier-data` 时仍使用简化实现；挂载完整 `rainier-data` 与 `managed` 后使用真实规则数据。
- 界面与卡牌文本仍有缺译（保留英文）；攻击 / 特性等部分效果文本未完全翻译。
- 本项目为非官方第三方 Mod 与自建局域网服务，可能违反游戏用户协议；账号风险请自行评估，请支持正版游戏。

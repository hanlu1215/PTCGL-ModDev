# PTCGL 客户端网络协议分析（社区服 / 局域网私服）

分析来源：

- 本机 QuaxlyTCG 安装包内嵌插件（`%LOCALAPPDATA%\Programs\QuaxlyTCG\resources\app.asar` 中的
  `Quaxly.PartyConnector.Core.dll`、`Quaxly.NetProxy.Core.dll`、`Quaxly.LoginXC.*`），用 ilspycmd 反编译；
- 游戏程序集 `ClientNetworking.dll`、`RainierClientSDK.dll`、`TPCINetworkSystem.dll`、`MatchLogic.dll`、
  `TPCI.RainierClient.dll`（游戏 1.45.1 / Unity 6000.3.5f2）。

> 结论先行：Quaxly 的“社区服 / PartyBar”协议没有被公开的第三方服务端实现；完整可对战的在线服需要实现
> 账号服务 + 游戏 REST API + STOMP/WebSocket 匹配服 + 服务器权威的卡牌规则引擎。本目录 Phase 1 先完成
> 可部署、可测试的服务端基础（服务发现、登录、路由、STOMP/WebSocket 中继、局域网发现、抓包日志）。

## 1. 社区服入口（Quaxly.PartyConnector）

客户端插件读取两项配置：`services`（`services.json` 完整 URL，非 loopback 必须 HTTPS）与 `partyId`（可打印 ASCII）。
`services.json` 是包含三个基址的 JSON：

```json
{
  "cdn": "https://nas.example:8443/cdn/",
  "api": "https://nas.example:8443/api/",
  "account": "https://nas.example:8443/"
}
```

解析规则（`ServiceDirectory.cs` / `Endpoints.cs`）：必须是 http/https（ws/wss 用于 socket）、host 不能是
`pokemon.com` 或 `*.pokemon.com`、不得含 userinfo/fragment；`api`/`account` 会被规范成带结尾 `/` 的基址。

客户端后续发往 `api` 的请求会带 `Authorization: Bearer <accessToken>` 与 `X-Party-Server-Id: <partyId>`
（`CommunityHttpPolicy`）。`HttpLayer.CreateHttpClient` 被替换为不自动重定向、不用 cookie 的 `HttpClientHandler`。

## 2. 账号服务（PartyBar Account）

来自 `Quaxly.PartyConnector.Account.AccountClient`（全部路径相对 `account` 基址）：

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| POST | `/api/game/login` | 开始登录，无请求体；返回 `{ requestId, pollSecret, loginUrl, expiresAt, intervalSeconds }` |
| GET | `<loginUrl>?requestId=...&platform=...` | 浏览器登录页（必须与 account 同源；查询串中必须恰好有一个与 `requestId` 相等的参数，不得包含 `pollSecret`/`refreshToken`/`accessToken`） |
| POST | `/api/game/login/poll` | 请求体 `{ requestId, pollSecret }`；未批准返回 `202 Accepted`，过期/重复返回 `410 Gone`，批准返回 `200 { refreshToken }` |
| POST | `/api/user/token` | `Authorization: Bearer <refreshToken>`；成功返回 `200 { accessToken, expiresAt }`（`accessToken` 不得等于 refresh，`expiresAt` 必须晚于当前时间）；无效返回 `401 { code: "UNAUTHENTICATED" }` |
| GET | `/api/user/profile` | `Authorization: Bearer <accessToken>`；返回 `200 { id, name }` |
| DELETE | `/api/user/session` | `Authorization: Bearer <refreshToken>`；撤销会话，返回 `204 No Content` |

时间字段为 ISO-8601（`expiresAt`）；`intervalSeconds` 为正整数轮询间隔。
另外客户端会调用 `/account/v1/external/token/auth`（游戏 SDK 鉴权），未成功时社区服会返回空响应体。

## 3. 路由与内容

- 路由：`POST {api}/user/v1/external/routing/route`（`HttpRouter.RouteEndpoint`）。
  响应模型 `ClientNetworking.Models.Routing.QueryRouteResponse`：
  ```json
  { "host": "lan", "serviceGroup": "lan", "apiEndpoint": "https://nas:8443/api/", "socketEndpoint": "wss://nas:8443/ws", "region": "lan" }
  ```
  `PartyStage.RouteForResponse` 要求 `apiEndpoint` 与 `services.json` 的 `api` 同源（scheme/host/port 相同），
  `socketEndpoint` 只能是 ws/wss 且非 pokemon.com；之后 REST 请求改用 `apiEndpoint`，WebSocket 连 `socketEndpoint`。
- WebSettings：`{cdn}/rainier/GameSettings/<version>/GameSettings.json`，格式 `{"data": { ...字符串键值... }}`
  （`DefaultGameSettingsEndpointController.ParseConfig`）。`contentpath` 等键会被映射到 CDN 基址；
  `env_redirect_enabled` 在社区服下被改为 `false`。
- 资产/卡表/本地化：走 `{cdn}`（社区服可做镜像或反向代理官方 CDN，或直接复用官方 CDN 域名）。

## 4. WebSocket / STOMP 协议

来自 `ClientNetworking.WebsocketWrapper`：

- WebSocket 升级请求头：`User-Agent`、`ReconnectNumber`、`ClientTimestamp`、`STOMPReceipts: enabled`、
  鉴权头（`TokenHolder.AddWebsocketUpgradeHeaders`，需 JWT/access token）、`X-SERVICE-GROUP`；
- 帧格式为 STOMP 文本帧，使用 `SEND` 帧携带业务负载（`Quaxly.PartyConnector.StompSendFrame`）：
  ```
  SEND
  pay:<消息名>
  content-type:application/json | application/octet-stream
  content-length:<字节数>

  <负载><NUL>
  ```
- 负载编解码由 `ClientNetworking.Codecs`（`FlatbuffersCodec` / `JsonCodec`）完成；`MessageDispatcher` 根据
  `ServerMessage` 派发。业务消息模型在 `ClientNetworking.Flatbuffers.*`，匹配相关处理器在
  `RainierClientSDK`：`MatchCreatedMessageHandler`、`MatchInputMessageHandler`、`MatchOperationMessageHandler`、
  `MatchRequestReadyMessageHandler` 等。

## 5. 对战逻辑现状（关键发现）

- 客户端 SDK 内含 `MatchLogic.dll`（完整卡牌规则/操作引擎）与 `RainierClientSDK.OfflineMatchMakerService`、
  `OfflineClient`、`OfflineAdapter`、`OfflineAI`：教程/离线模式在客户端进程内用 `OfflineClient` + `OfflineMessageHandler`
  直接驱动 `MatchLogic`，不经过网络；
- 在线对战模式下，客户端把玩家操作（`OperationType`: Use/Place/Evolve/Attach/Retreat/End/Start/Quit/Emote…）
  发给服务器，服务器返回 `MatchOperationResult`（包含 `OperationStatus`、`PlayerSelection`、`MatchBoard` 增量等）；
  即**规则权威在服务器侧**（或需复用 `MatchLogic.dll` 作为服务端引擎）。
- 因此一个完整私服的匹配服至少需要：
  1. 匹配队列/房间与 `MatchCreated` / `ReadyUp` / 断线重连协议；
  2. 将客户端 FlatBuffers 消息解码为 `MatchLogic` 的玩家操作，调用 `MatchLogic` 计算并回发结果；
  3. 牌库/库存/卡表/配置等服务端状态与卡表版本校验。

## 6. 本目录 Phase 1 实现范围

已实现并带自动测试（`server/test/server.test.js`）：

- `GET /services.json`、`GET /health`、`GET /api/lan/info`；
- 账号服务全流程：`/api/game/login`、浏览器批准页 `GET/POST /login`、`/api/game/login/poll`、
  `/api/user/token`、`/api/user/profile`、`DELETE /api/user/session`（与 `AccountClient` 契约一致）；
- 路由：`POST /api/user/v1/external/routing/route`（返回同源 api 与 ws endpoint）；
- WebSocket（RFC6455 最小实现，无第三方依赖）+ STOMP（`CONNECT`/`CONNECTED`、`SUBSCRIBE`/`UNSUBSCRIBE`、
  `SEND` 广播到同 destination 的所有订阅者、`DISCONNECT`、`RECEIPT`、二进制 body 含 NUL 的 `content-length` 解析）；
- `GET /api/lan/debug/stomp` 查看最近 STOMP 帧概要，便于后续抓包分析；
- UDP 47820 局域网发现应答/广播（`PTCGL_LAN_DISCOVER`）。

尚未实现（Phase 2 及以后）：完整 REST API（profile 扩展、库存、卡组、配置文档、FlatBuffer 响应等）、
GameSettings 真实键值、CDN 资源镜像、游戏内协议消息（FlatBuffers 编解码）、匹配/对战服、客户端重定向插件。

# 客户端接入说明（Phase 2 待实现）

当前游戏客户端不会自动连接本目录的局域网服务器；需要客户端侧补丁把社区服入口指向 NAS。
可参考本机 Quaxly 的 `Quaxly.PartyConnector` 插件（仅作协议/补丁点研究，配置格式如下）：

```json
{
  "Quaxly.PartyConnector": {
    "services": "https://192.168.1.10:8443/services.json",
    "partyId": "lan"
  }
}
```

其关键补丁点（来自反编译）：

- `TPCI.GameSettings.GameSettingsEndpointSettings.GetConfigPath` → `{cdn}/rainier/GameSettings/<version>/GameSettings.json`
- `DefaultGameSettingsEndpointController.GetValue` → 覆盖 `env_redirect_enabled=false`、`contentpath` 指向社区 CDN
- `TPCI.NetworkSystem.NetworkHandler.CheckInternetConnection` / `IsConnectedToInternet` → 跳过公网连通性探测
- `TPCI.Login.LoginManager.Initialize`（或 `PlatformRainierClient.Setup`）→ 改用社区账号登录流程
- `ClientNetworking.HttpLayer.CreateHttpClient` → 不自动重定向/无 cookie，附加 `X-Party-Server-Id` 与 Bearer
- `ClientNetworking.HttpRouter` → 使用 `/user/v1/external/routing/route` 返回的 `apiEndpoint` / `socketEndpoint`

Phase 2 将在本目录实现一个独立的 BepInEx 客户端插件（或并入 `PTCGL.ChineseMod`），功能包括：

1. 读取局域网服务器地址（或 UDP 广播自动发现）；
2. 实现与 `Quaxly.PartyConnector` 等价的 endpoint 重定向、账号登录替代（打开本服 `/login` 页面）；
3. 证书处理（信任局域网自签 CA 或开发模式忽略校验仅限局域网）；
4. 与游戏内 FlatBuffers 匹配消息对接（发送玩家操作、接收服务器结果）。

注意：登录/重定向补丁需要与服务端 Phase 2 的接口同步开发，当前仅完成服务端 Phase 1 基础。

## 实验进度（2026-12-17）

- `client/PTCGL.LanBridge/Plugin.cs`（BepInEx 插件）已实现：
  - 应用非 ASCII 安装路径的 `AssemblyName.Create` 修复；
  - 为 HarmonyX 2.9 安装字符串类型名解析前缀（HarmonyX 2.16 的 `[HarmonyPatch("Namespace.Type", ...)]` 写法在 2.9 下会失败）；
  - 加载 `Quaxly.PatchRuntime.dll` 与 `Quaxly.PartyConnector.Core.dll`，生成 `quaxly-config.json` 并设置
    `QUAXLY_PATCH_CONFIG`，逐个补丁类应用（66/67 成功，1 个 `PlatformSetupPatch.AuthCallPatch` 因
    HarmonyX 2.9 不支持 `MethodType.Async` 被跳过）；
  - 配置项：`BepInEx/config/ptcgl.lan.bridge.cfg` 的 `Lan.ServicesUrl`、`Lan.PartyId`。
- 实测：客户端已访问本服账号登录（浏览器批准后服务端记录用户），并在 `POST /api/account/v1/external/token/register`
  发出 FlatBuffers 请求（已抓包保存在 `data/capture/http.jsonl`）。服务端尚未实现该接口；
  下一步需要解决 HarmonyX 2.16 异步补丁（或自行等价实现 AuthCallPatch）并补齐 SDK 注册/鉴权接口。
- 桥接加载 Quaxly 二进制仅用于本地互操作性研究/抓包；正式发布客户端时应实现独立重定向插件，不依赖 Quaxly 安装。

# 小天冠山加速器（QuaxlyTCG / Quaxly.NetProxy）实现分析

分析对象：本机安装的 `%LOCALAPPDATA%\Programs\QuaxlyTCG`（Electron 应用 `resources/app.asar` 内嵌的
`Quaxly.NetProxy.Core.dll`、`Quaxly.NetProxy.Desktop.dll`，使用 ilspycmd 反编译）；配置来自
`%TEMP%\quaxly-host-config.json` 与 `%APPDATA%\Quaxly TCG\web-config.data`。

## 1. 它做了什么

`web-config.data` 中 `"networkAcceleration": true`、`"useSystemProxy": false`。`quaxly-host-config.json`：

```json
"Quaxly.NetProxy": {
  "host": "https://pelican.mivm.cn/",
  "privacyKey": "<已脱敏>"
}
```

加速并非设置系统/进程 HTTP 代理，而是由游戏内插件 `Quaxly.NetProxy` 做**反向代理 URL 改写**：

- `ProxySettings.ShouldProxy` 只匹配 `*.pokemon.com`（`HostSuffix = ".pokemon.com"`，如 `access.pokemon.com`、`me.pokemon.com`、`cdn.studio-prod.pokemon.com`）；`www.pokemon.com`、`www.gstatic.com`、`www.google.com` 等**不经过加速器**，走直连。
- `ProxyUrlRewriter.TryRewrite` 把 `https://<host>.pokemon.com/<path>` 改写为
  `https://pelican.mivm.cn/<原 host>/<path>`；
- 隐私模式（`privacyKey`）下改为固定端点 `https://pelican.mivm.cn/api/v1/connect`，把原始目标加密进
  `X-Quaxly-Auth` 头（AES-CBC + HMAC-SHA256，`PrivacyEnvelope`），由反代服务端解密转发；
- WebSocket（`ws`/`wss`）同样改写为反代端点；
- 覆盖的 HTTP 栈（即游戏实际会用到的全部栈）：
  - `UnityWebRequest.SendWebRequest`（UnityWebRequest 前缀改写 `uri` 或私密端点）；
  - `HttpMessageInvoker.SendAsync` / `HttpClient.SendAsync/PostAsync/Get*Async`；
  - `HttpWebRequest` 的路径由 `ClientWebSocket.ConnectAsync` 等改写；`HttpWebRequest` 亦被单独处理；
  - `ClientWebSocket.ConnectAsync`（`ClientWebSocketConnectPatch`）。

另有一条“系统/本地代理”模式（`Quaxly.UI` 插件 `httpProxy` 选项）：Electron 启动器读取系统 HTTP 代理后把
`UNITY_PROXYSERVER` 环境变量传给游戏进程；`Quaxly.NetProxy` 据此：

- UnityWebRequest 使用 Unity 原生 `UNITY_PROXYSERVER`；
- Patch `HttpWebRequest.GetServicePoint`：把实例私有字段 `proxy` 设为 `HttpProxySettings` 并清空 `servicePoint`；
- Patch `System.Net.WebSockets.WebSocketHandle.ConnectSocketAsync(string host, int port, CancellationToken)`：
  改为经代理发送 `CONNECT host:port HTTP/1.1` 建立隧道；并 Patch `WebSocketHandle.Dispose` 取消 `_abortSource`。

## 2. 我们此前遗漏的环节

v0.3.0 只设置了 `HTTP_PROXY/HTTPS_PROXY/ALL_PROXY/NO_PROXY` 与 `WebRequest.DefaultWebProxy`，因此：

1. **`ClientWebSocket` 完全不走代理**：Mono 的 `WebSocketHandle.ConnectSocketAsync` 直接 `Dns.GetHostAddressesAsync` + `Socket.Connect`，不读取任何代理环境变量或 `DefaultWebProxy`。开启 TUN 时 IP 层被 Clash 接管所以能连；仅挂 7890 时 WebSocket 直连，与登录/大厅相关的连接失败或拿到异常响应（日志中 `Got error response: Forbidden`），随后卡住。
2. **`HttpWebRequest`/`HttpClient` 依赖 `DefaultWebProxy` 不可靠**：部分请求实例上并未生效（或已被缓存 ServicePoint），Quaxly 因此直接设置实例 `proxy` 字段。
3. **未设置 Unity 的原生变量 `UNITY_PROXYSERVER`**：UnityPlayer 明确支持该变量（`UnityPlayer.dll` 字符串 `Setting up proxyserver from UNITY_PROXYSERVER environment variable`），
   Quaxly 的本地代理模式即使用它；它比通用环境变量更贴合 UnityWebRequest 的实现。
4. **连通性探针 5 秒超时过短**：游戏 `NetworkHandler.CheckInternetConnection` 依次对
   `www.gstatic.com`、`www.google.com`、`www.pokemon.com/us` 发真实 GET，单次 `timeout = 5`。经 Clash 转发到远端节点时首个请求（DNS/规则匹配 + CONNECT + TLS）
   实测可能超过 5 秒（curl 实测 1–8 秒波动），3 个全超时即弹出“找不到网络连接”（默认 errorCode 10011，15/61）。

## 3. 本插件的对应改动（v0.3.1）

- `ProxyConfig`：设置 `UNITY_PROXYSERVER`（`host:port`）、`UNITY_NOPROXY`，保存活动代理与 `NoProxy` 主机判断；
- `ProxyStacksPatch`：
  - `HttpWebRequest.GetServicePoint` 前缀：强制使用 `ActiveWebProxy` 并清空 `servicePoint`；
  - `WebSocketHandle.ConnectSocketAsync` 前缀：通过 `HttpProxyTunnel` 向代理发送 `CONNECT` 建隧道（30 秒超时，支持取消/关闭中止，支持 `Proxy-Authorization: Basic`），`Dispose`/异常时清理；NoProxy 命中的主机仍直连；
- `NetworkProbePatch`：仅在配置了代理时生效，保持原探针地址、真实请求和 `result != ConnectionError` 判定，仅把超时改为 15 秒，并输出
  `Connectivity probe via proxy: connected=...` 日志；
- 不改动游戏网络协议，不引入任何第三方中继服务器；所有流量仍只发往用户自己配置的代理（或 NoProxy 直连）。

## 4. 验证结果

- 环境：Clash Verge 关闭 TUN（`verge.yaml: enable_tun_mode: false`），仅 `ProxyUrl=http://127.0.0.1:7890`、`NoProxy=cdn.studio-prod.pokemon.com`；
- v0.3.0 + 仅补探针超时：`Connectivity probe via proxy: connected=True`，但随后 `Got error response: Forbidden`，未进入主菜单；
- v0.3.1（补齐 HttpWebRequest + WebSocket + UNITY_PROXYSERVER）：主菜单加载完成（`main menu scene loaded: MainMenu_3_Landscape`），
  卡图清单加载（31,932 个包），并加载 107 个中文卡图资源包（`Chinese card image loaded: ... total 107`），无 curl 超时/异常。

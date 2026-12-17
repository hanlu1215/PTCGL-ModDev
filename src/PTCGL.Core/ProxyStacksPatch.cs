using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine.Networking;

namespace PTCGL.Core
{
    /// <summary>
    /// Covers the game's network stacks that do not read proxy environment variables or
    /// WebRequest.DefaultWebProxy on their own (the same gaps Quaxly.NetProxy patches):
    ///  - Mono HttpWebRequest instances (also used by Mono's HttpClient): force the instance
    ///    proxy field and drop any cached ServicePoint;
    ///  - ClientWebSocket (System.Net.WebSockets.WebSocketHandle.ConnectSocketAsync): open an
    ///    HTTP CONNECT tunnel through the configured proxy;
    ///  - UnityWebRequest: relies on the UNITY_PROXYSERVER/UNITY_NOPROXY variables set by
    ///    ProxyConfig.Apply before any request is made.
    /// Only active when Network.ProxyUrl is configured and is an http/https proxy.
    /// </summary>
    public static class ProxyStacksPatch
    {
        private static ManualLogSource _log;
        private static FieldInfo _httpProxyField;
        private static FieldInfo _servicePointField;
        private static FieldInfo _abortSourceField;
        private static int _warnCount;

        public static void Apply(Harmony harmony, ManualLogSource log)
        {
            _log = log;
            if (!ProxyConfig.IsActive || ProxyConfig.ActiveWebProxy == null
                || ProxyConfig.ActiveProxyUri == null
                || (ProxyConfig.ActiveProxyUri.Scheme != "http" && ProxyConfig.ActiveProxyUri.Scheme != "https"))
            {
                return;
            }

            try
            {
                _httpProxyField = AccessTools.Field(typeof(HttpWebRequest), "proxy");
                _servicePointField = AccessTools.Field(typeof(HttpWebRequest), "servicePoint");
                var getServicePoint = AccessTools.Method(typeof(HttpWebRequest), "GetServicePoint", Type.EmptyTypes);
                if (getServicePoint != null && _httpProxyField != null)
                {
                    harmony.Patch(getServicePoint, prefix: new HarmonyMethod(typeof(ProxyStacksPatch), nameof(HttpWebRequestGetServicePointPrefix)));
                    log.LogInfo("[zh-CN] Patched HttpWebRequest.GetServicePoint (process proxy)");
                }
                else
                {
                    WarnOnce("HttpWebRequest.GetServicePoint not found; relying on WebRequest.DefaultWebProxy.");
                }
            }
            catch (Exception ex)
            {
                WarnOnce("HttpWebRequest patch failed: " + ex.GetType().Name + ": " + ex.Message);
            }

            try
            {
                var clientWebSocketType = typeof(System.Net.WebSockets.ClientWebSocket);
                var handleType = clientWebSocketType.Assembly.GetType("System.Net.WebSockets.WebSocketHandle", false);
                var connect = handleType != null
                    ? AccessTools.Method(handleType, "ConnectSocketAsync", new[] { typeof(string), typeof(int), typeof(CancellationToken) })
                    : null;
                _abortSourceField = handleType != null ? AccessTools.Field(handleType, "_abortSource") : null;
                if (connect != null && _abortSourceField != null)
                {
                    harmony.Patch(connect, prefix: new HarmonyMethod(typeof(ProxyStacksPatch), nameof(WebSocketConnectSocketPrefix)));
                    var dispose = AccessTools.Method(handleType, "Dispose", Type.EmptyTypes);
                    if (dispose != null)
                    {
                        harmony.Patch(dispose, prefix: new HarmonyMethod(typeof(ProxyStacksPatch), nameof(WebSocketDisposePrefix)));
                    }
                    log.LogInfo("[zh-CN] Patched WebSocketHandle.ConnectSocketAsync (HTTP CONNECT tunnel via proxy)");
                }
                else
                {
                    WarnOnce("WebSocketHandle.ConnectSocketAsync not found; WebSocket connections will not use the proxy.");
                }
            }
            catch (Exception ex)
            {
                WarnOnce("WebSocket patch failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void WarnOnce(string message)
        {
            if (Interlocked.Increment(ref _warnCount) <= 4 && _log != null)
            {
                _log.LogWarning("[zh-CN] Proxy: " + message);
            }
        }

        // ---------------- HttpWebRequest ----------------

        public static bool HttpWebRequestGetServicePointPrefix(HttpWebRequest __instance)
        {
            if (!ProxyConfig.IsActive || __instance == null || ProxyConfig.ActiveWebProxy == null)
            {
                return true;
            }

            try
            {
                if (_httpProxyField != null && ReferenceEquals(_httpProxyField.GetValue(__instance), ProxyConfig.ActiveWebProxy))
                {
                    return true;
                }

                if (_httpProxyField != null)
                {
                    _httpProxyField.SetValue(__instance, ProxyConfig.ActiveWebProxy);
                }
                if (_servicePointField != null)
                {
                    _servicePointField.SetValue(__instance, null);
                }
            }
            catch (Exception ex)
            {
                WarnOnce("could not set HttpWebRequest proxy: " + ex.GetType().Name);
            }
            return true;
        }

        // ---------------- ClientWebSocket (Mono WebSocketHandle) ----------------

        public static bool WebSocketConnectSocketPrefix(object __instance, string host, int port, CancellationToken cancellationToken, ref Task<Socket> __result)
        {
            if (!ProxyConfig.IsActive || ProxyConfig.ActiveProxyUri == null || __instance == null)
            {
                return true;
            }
            if (ProxyConfig.IsHostBypassed(host))
            {
                return true;
            }

            try
            {
                var abortSource = _abortSourceField != null ? _abortSourceField.GetValue(__instance) as CancellationTokenSource : null;
                var abortToken = abortSource != null ? abortSource.Token : CancellationToken.None;
                __result = HttpProxyTunnel.ConnectAsync(ProxyConfig.ActiveProxyUri, host, port, cancellationToken, abortToken);
                return false;
            }
            catch (Exception ex)
            {
                WarnOnce("WebSocket tunnel setup failed: " + ex.GetType().Name);
                return true;
            }
        }

        public static void WebSocketDisposePrefix(object __instance)
        {
            if (!ProxyConfig.IsActive || __instance == null || _abortSourceField == null)
            {
                return;
            }

            try
            {
                var abortSource = _abortSourceField.GetValue(__instance) as CancellationTokenSource;
                abortSource?.Cancel();
            }
            catch { }
        }
    }

    /// <summary>
    /// Minimal HTTP CONNECT tunnel for WebSocket connections through the configured proxy.
    /// </summary>
    internal static class HttpProxyTunnel
    {
        private const int MaximumResponseHeaderBytes = 16384;
        private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

        public static Task<Socket> ConnectAsync(Uri proxy, string host, int port, CancellationToken cancellationToken, CancellationToken abortToken)
        {
            return ConnectCoreAsync(proxy, host, port, cancellationToken, abortToken);
        }

        private static async Task<Socket> ConnectCoreAsync(Uri proxy, string host, int port, CancellationToken cancellationToken, CancellationToken abortToken)
        {
            if (proxy == null || proxy.Scheme != "http" || string.IsNullOrEmpty(proxy.Host) || proxy.Port <= 0)
            {
                throw new InvalidOperationException("The configured proxy does not support HTTP CONNECT.");
            }
            if (port < 1 || port > 65535 || string.IsNullOrEmpty(host))
            {
                throw new InvalidOperationException("Invalid WebSocket tunnel destination.");
            }

            using (var timeout = new CancellationTokenSource(ConnectTimeout))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, abortToken, timeout.Token))
            {
                var token = linked.Token;
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    using (token.Register(state => { try { ((Socket)state).Dispose(); } catch { } }, socket))
                    {
                        token.ThrowIfCancellationRequested();
                        await ConnectSocketAsync(socket, proxy.IdnHost, proxy.Port, token).ConfigureAwait(false);

                        using (var stream = new NetworkStream(socket, ownsSocket: false))
                        {
                            var authority = (host.Contains(":") ? "[" + host.Trim('[', ']') + "]" : new IdnMapping().GetAscii(host))
                                + ":" + port.ToString(CultureInfo.InvariantCulture);
                            var request = "CONNECT " + authority + " HTTP/1.1\r\nHost: " + authority + "\r\n";
                            if (!string.IsNullOrEmpty(proxy.UserInfo))
                            {
                                var credentials = Uri.UnescapeDataString(proxy.UserInfo);
                                request += "Proxy-Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials)) + "\r\n";
                            }
                            var bytes = Encoding.ASCII.GetBytes(request + "\r\n");
                            await stream.WriteAsync(bytes, 0, bytes.Length, token).ConfigureAwait(false);
                            await ReadResponseAsync(stream, token).ConfigureAwait(false);
                        }
                    }

                    token.ThrowIfCancellationRequested();
                    return socket;
                }
                catch (Exception)
                {
                    try { socket.Dispose(); } catch { }
                    cancellationToken.ThrowIfCancellationRequested();
                    abortToken.ThrowIfCancellationRequested();
                    if (timeout.IsCancellationRequested)
                    {
                        throw new TimeoutException("The HTTP proxy connection timed out.");
                    }
                    throw new IOException("Unable to establish the HTTP proxy tunnel.");
                }
            }
        }

        private static Task ConnectSocketAsync(Socket socket, string host, int port, CancellationToken token)
        {
            return Task.Run(() =>
            {
                if (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
                socket.Connect(host, port);
            }, token);
        }

        private static async Task ReadResponseAsync(NetworkStream stream, CancellationToken token)
        {
            var buffer = new byte[MaximumResponseHeaderBytes];
            var count = 0;
            while (count < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer, count, buffer.Length - count, token).ConfigureAwait(false);
                if (read <= 0)
                {
                    throw new IOException("The HTTP proxy closed the connection.");
                }

                var scanFrom = Math.Max(0, count - 3);
                count += read;
                for (var i = scanFrom; i + 3 < count; i++)
                {
                    if (buffer[i] == 13 && buffer[i + 1] == 10 && buffer[i + 2] == 13 && buffer[i + 3] == 10)
                    {
                        var header = Encoding.ASCII.GetString(buffer, 0, i);
                        var firstLine = header.Split(new[] { "\r\n" }, StringSplitOptions.None)[0];
                        var parts = firstLine.Split(' ');
                        int code;
                        if (parts.Length < 2
                            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out code)
                            || code != 200)
                        {
                            throw new IOException("The HTTP proxy rejected the tunnel: " + firstLine);
                        }
                        return;
                    }
                }
            }
            throw new IOException("The HTTP proxy response header is too large.");
        }
    }
}

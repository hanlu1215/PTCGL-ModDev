using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;
using BepInEx.Logging;

namespace PTCGL.Core
{
    /// <summary>
    /// Optional client-side HTTP proxy for the game process. Off by default (empty
    /// ProxyUrl). When configured, applies the proxy to every HTTP stack used by the game:
    ///  - standard proxy environment variables (HTTP_PROXY/HTTPS_PROXY/ALL_PROXY + NO_PROXY),
    ///  - Unity's UnityWebRequest variables (UNITY_PROXYSERVER / UNITY_NOPROXY),
    ///  - WebRequest.DefaultWebProxy and per-request HttpWebRequest instances,
    ///  - ClientWebSocket TCP connections (via an HTTP CONNECT tunnel, see ProxyStacksPatch).
    /// It does not modify the game's network protocol or redirect traffic anywhere other than
    /// the user's own proxy. NoProxy accepts a comma/semicolon separated list of hostnames
    /// that should bypass the proxy (useful when a CDN is faster/more reliable on a direct
    /// connection).
    /// </summary>
    public static class ProxyConfig
    {
        public static bool IsActive { get; private set; }
        public static Uri ActiveProxyUri { get; private set; }
        public static WebProxy ActiveWebProxy { get; private set; }
        public static IReadOnlyList<string> BypassHosts { get; private set; } = new string[0];

        public static bool Apply(string proxyUrl, string noProxy, ManualLogSource log)
        {
            var bypassHosts = ParseBypassHosts(noProxy);
            IsActive = false;
            ActiveProxyUri = null;
            ActiveWebProxy = null;
            BypassHosts = bypassHosts;

            if (string.IsNullOrWhiteSpace(proxyUrl))
            {
                log.LogInfo("[zh-CN] Proxy: disabled (Network.ProxyUrl is empty).");
                return false;
            }

            var trimmed = proxyUrl.Trim();
            if (trimmed.IndexOf("://", StringComparison.Ordinal) < 0)
            {
                trimmed = "http://" + trimmed;
            }

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
                || (uri.Scheme != "http" && uri.Scheme != "https" && uri.Scheme != "socks5" && uri.Scheme != "socks5h")
                || string.IsNullOrEmpty(uri.Host))
            {
                log.LogWarning("[zh-CN] Proxy: invalid Network.ProxyUrl value; proxy is NOT applied.");
                return false;
            }

            var normalized = uri.ToString();
            foreach (var name in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "http_proxy", "https_proxy", "all_proxy" })
            {
                Environment.SetEnvironmentVariable(name, normalized);
            }

            // Unity's native UnityWebRequest/curl proxy variables. Value format is
            // [http://]host:port; the game expects an HTTP proxy here, so only set them for
            // http/https proxies (SOCKS is still covered by libcurl's generic variables).
            if (uri.Scheme == "http" || uri.Scheme == "https")
            {
                Environment.SetEnvironmentVariable("UNITY_PROXYSERVER", uri.Host + ":" + uri.Port);
            }

            if (bypassHosts.Count > 0)
            {
                var list = string.Join(",", bypassHosts);
                Environment.SetEnvironmentVariable("NO_PROXY", list);
                Environment.SetEnvironmentVariable("no_proxy", list);
                Environment.SetEnvironmentVariable("UNITY_NOPROXY", list);
            }
            else
            {
                Environment.SetEnvironmentVariable("UNITY_NOPROXY", null);
            }

            if (uri.Scheme == "http" || uri.Scheme == "https")
            {
                try
                {
                    var webProxy = new WebProxy(uri) { BypassProxyOnLocal = false };
                    if (bypassHosts.Count > 0)
                    {
                        var patterns = new List<string>();
                        foreach (var host in bypassHosts)
                        {
                            patterns.Add("^https?://([^/]*\\.)?" + Regex.Escape(host) + "(:\\d+)?(/.*)?$");
                        }
                        webProxy.BypassList = patterns.ToArray();
                    }
                    WebRequest.DefaultWebProxy = webProxy;
                    ActiveWebProxy = webProxy;
                    ActiveProxyUri = uri;
                    IsActive = true;
                }
                catch (Exception ex)
                {
                    log.LogWarning("[zh-CN] Proxy: could not set WebRequest.DefaultWebProxy: " + ex.GetType().Name);
                }
            }
            else
            {
                log.LogWarning("[zh-CN] Proxy: SOCKS is only applied to libcurl-based requests via environment variables.");
            }

            log.LogInfo("[zh-CN] Proxy: game process proxy set to " + normalized
                + (bypassHosts.Count > 0 ? " (bypass: " + string.Join(",", bypassHosts) + ")" : string.Empty)
                + " (client-side routing only).");
            return true;
        }

        /// <summary>True when the hostname matches one of the NoProxy entries (exact or subdomain).</summary>
        public static bool IsHostBypassed(string host)
        {
            if (string.IsNullOrEmpty(host))
            {
                return false;
            }

            var hosts = BypassHosts;
            for (var i = 0; i < hosts.Count; i++)
            {
                var b = hosts[i];
                if (string.Equals(host, b, StringComparison.OrdinalIgnoreCase)
                    || (host.Length > b.Length
                        && host.EndsWith(b, StringComparison.OrdinalIgnoreCase)
                        && host[host.Length - b.Length - 1] == '.'))
                {
                    return true;
                }
            }
            return false;
        }

        private static List<string> ParseBypassHosts(string noProxy)
        {
            var hosts = new List<string>();
            if (string.IsNullOrWhiteSpace(noProxy))
            {
                return hosts;
            }

            foreach (var raw in noProxy.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var host = raw.Trim();
                if (host.Length == 0)
                {
                    continue;
                }

                // Accept either "example.com" or ".example.com" (both mean domain + subdomains).
                if (host[0] == '.')
                {
                    host = host.Substring(1);
                }

                if (host.Length > 0 && !hosts.Contains(host))
                {
                    hosts.Add(host);
                }
            }

            return hosts;
        }
    }
}

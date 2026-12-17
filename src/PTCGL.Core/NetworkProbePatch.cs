using System;
using System.Collections;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using TPCI.NetworkSystem;
using UnityEngine;
using UnityEngine.Networking;

namespace PTCGL.Core
{
    /// <summary>
    /// When Network.ProxyUrl is active, replace the game's startup connectivity probe
    /// (NetworkHandler.CheckInternetConnection) with an equivalent probe that uses a longer
    /// timeout. The original probe issues real UnityWebRequest GETs to three bare hostnames
    /// with a 5-second timeout each; when traffic goes through a local HTTP proxy that forwards
    /// to a remote node, the first request (DNS/rule match + proxy CONNECT + TLS) can take
    /// longer than 5 seconds, so all three probes time out and the game shows the "no network
    /// connection" popup (code 10011 at 15/61) even though the proxy is working.
    ///
    /// Behaviour is otherwise identical to the game's method: same addresses, real network
    /// requests, success criterion is "result != ConnectionError" (any HTTP response counts),
    /// updates inNetCheck/_isConnected and invokes the IParamCommand&lt;bool&gt; callback.
    /// Without a configured proxy this patch is not applied.
    /// </summary>
    public static class NetworkProbePatch
    {
        public const int ProxyProbeTimeoutSeconds = 15;

        private static ManualLogSource _log;

        public static void Apply(Harmony harmony, ManualLogSource log, bool proxyActive)
        {
            _log = log;
            if (!proxyActive)
            {
                return;
            }

            try
            {
                var method = AccessTools.Method(typeof(NetworkHandler), "CheckInternetConnection");
                if (method == null)
                {
                    log.LogWarning("[zh-CN] NetworkHandler.CheckInternetConnection not found; connectivity probe timeout not adjusted.");
                    return;
                }

                harmony.Patch(method, prefix: new HarmonyMethod(typeof(NetworkProbePatch), nameof(Prefix)));
                log.LogInfo("[zh-CN] Patched NetworkHandler.CheckInternetConnection (proxy probe timeout " + ProxyProbeTimeoutSeconds + "s)");
            }
            catch (Exception ex)
            {
                log.LogWarning("[zh-CN] Failed to patch NetworkHandler.CheckInternetConnection: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        public static bool Prefix(NetworkHandler __instance, object __0, ref IEnumerator __result)
        {
            if (__instance == null)
            {
                return true;
            }

            __result = Probe(__instance, __0);
            return false;
        }

        private static IEnumerator Probe(NetworkHandler instance, object command)
        {
            var type = typeof(NetworkHandler);
            var inNetCheckField = AccessTools.Field(type, "inNetCheck");
            var connectedField = AccessTools.Field(type, "_isConnected");
            var addressesField = AccessTools.Field(type, "internetTestAddresses");

            string[] addresses = null;
            try
            {
                addresses = addressesField != null ? addressesField.GetValue(instance) as string[] : null;
            }
            catch { }
            if (addresses == null || addresses.Length == 0)
            {
                addresses = new[] { "www.gstatic.com", "www.google.com", "www.pokemon.com/us" };
            }

            try { inNetCheckField?.SetValue(instance, true); } catch { }

            var connected = false;
            var attempts = 0;
            for (var i = 0; i < addresses.Length; i++)
            {
                var address = addresses[i];
                if (string.IsNullOrEmpty(address))
                {
                    continue;
                }

                UnityWebRequest request = null;
                try
                {
                    request = UnityWebRequest.Get(address);
                    request.timeout = ProxyProbeTimeoutSeconds;
                }
                catch (Exception ex)
                {
                    if (_log != null) _log.LogWarning("[zh-CN] Connectivity probe request failed to start: " + ex.GetType().Name);
                    continue;
                }

                attempts++;
                yield return request.SendWebRequest();

                if (request.result != UnityWebRequest.Result.ConnectionError)
                {
                    connected = true;
                }
                else
                {
                    try { Debug.Log("<color=cyan> Unable to ping " + address + "</color>"); } catch { }
                    if (_log != null)
                    {
                        _log.LogWarning("[zh-CN] Connectivity probe timed out/failed via proxy (" + ProxyProbeTimeoutSeconds + "s): " + address + " [" + request.error + "]");
                    }
                }

                try { request.Dispose(); } catch { }
                if (connected)
                {
                    break;
                }
            }

            try { connectedField?.SetValue(instance, connected); } catch { }
            try { inNetCheckField?.SetValue(instance, false); } catch { }

            if (_log != null)
            {
                _log.LogInfo("[zh-CN] Connectivity probe via proxy: connected=" + connected + " after " + attempts + " request(s).");
            }

            if (command != null)
            {
                try
                {
                    var execute = command.GetType().GetMethod("Execute");
                    if (execute != null)
                    {
                        execute.Invoke(command, new object[] { connected });
                    }
                }
                catch { }
            }
        }
    }
}

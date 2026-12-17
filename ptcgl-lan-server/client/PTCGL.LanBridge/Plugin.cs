using System;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace Ptcgl.LanBridge
{
    /// <summary>
    /// Phase-2 experimental BepInEx bridge: loads Quaxly.PartyConnector.Core (placed next to
    /// this DLL together with Quaxly.PatchRuntime.dll) and points it at the LAN community
    /// server configured in BepInEx/config/ptcgl.lanbridge.cfg.
    /// Used to redirect the game to the LAN server and capture the remaining protocol surface.
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "ptcgl.lan.bridge";
        public const string PluginName = "PTCGL LAN Bridge (experimental)";
        public const string PluginVersion = "0.1.0";

        internal ConfigEntry<string> ServicesUrl;
        internal ConfigEntry<string> PartyId;
        internal ConfigEntry<string> GameVersion;

        private static Harmony _assemblyFixHarmony;

        private static void ApplyAssemblyNameFix(ManualLogSource logger)
        {
            // Non-ASCII install path ("Pokémon") breaks MonoMod/Harmony wrapper generation
            // unless Mono's AssemblyName.Create is told not to fill the code base.
            try
            {
                var create = typeof(AssemblyName).GetMethod(
                    "Create",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(Assembly), typeof(bool) },
                    null);
                if (create != null)
                {
                    _assemblyFixHarmony = new Harmony("ptcgl.lan.assemblynamefix");
                    _assemblyFixHarmony.Patch(create,
                        prefix: new HarmonyMethod(typeof(Plugin), nameof(AssemblyNameCreatePrefix)));
                    logger.LogInfo("[lan-bridge] AssemblyName.Create workaround applied.");
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning("[lan-bridge] AssemblyName workaround failed: " + ex.Message);
            }
        }

        private static void AssemblyNameCreatePrefix(ref bool fillCodebase)
        {
            fillCodebase = false;
        }

        /// <summary>
        /// HarmonyX 2.9 cannot resolve some HarmonyX 2.16-only patch attributes (e.g.
        /// MethodType.Async used by PlatformSetupPatch.AuthCallPatch), and Harmony.PatchAll
        /// aborts at the first failing class. Apply each attributed class individually so the
        /// rest of PartyConnector's patches still load; failed classes are logged.
        /// </summary>
        private static void ApplyPartyConnectorPatches(Harmony harmony, Assembly connector, ManualLogSource logger)
        {
            var applied = 0;
            var skipped = 0;
            foreach (var type in connector.GetTypes())
            {
                var hasAttr = false;
                foreach (var a in type.GetCustomAttributes(true))
                {
                    var n = a.GetType().Name;
                    if (n == "HarmonyPatch" || n == "HarmonyPatchAll") { hasAttr = true; break; }
                }
                if (!hasAttr) continue;
                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                    applied++;
                }
                catch (Exception ex)
                {
                    skipped++;
                    var inner = ex;
                    while (inner.InnerException != null) inner = inner.InnerException;
                    logger.LogWarning("[lan-bridge] patch class skipped: " + type.FullName + " -> " + inner.GetType().Name + ": " + inner.Message);
                }
            }
            logger.LogInfo("[lan-bridge] PartyConnector patch classes applied=" + applied + ", skipped=" + skipped);
        }

        private static FieldInfo _hmDeclaringTypeField;
        private static FieldInfo _hmQualifiedNameField;

        /// <summary>
        /// Quaxly's PartyConnector is built against HarmonyX 2.16, which resolves
        /// "[HarmonyPatch("Namespace.TypeName", ...)]" string targets across loaded assemblies.
        /// BepInEx 5 ships HarmonyX 2.9, whose HarmonyMethod.GetDeclaringType only calls
        /// Type.GetType(name) (resolving against 0Harmony itself and throwing). This small
        /// prefix makes string targets resolve across loaded assemblies.
        /// </summary>
        private static void InstallHarmonyMethodResolver(ManualLogSource logger)
        {
            try
            {
                var hmType = typeof(HarmonyMethod);
                _hmDeclaringTypeField = hmType.GetField("declaringType", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                _hmQualifiedNameField = hmType.GetField("assemblyQualifiedDeclaringTypeName", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var getDeclaring = hmType.GetMethod("GetDeclaringType", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (getDeclaring == null || _hmDeclaringTypeField == null || _hmQualifiedNameField == null) return;
                var h = new Harmony("ptcgl.lan.harmonyresolver");
                h.Patch(getDeclaring, prefix: new HarmonyMethod(typeof(Plugin), nameof(GetDeclaringTypePrefix)));
                logger.LogInfo("[lan-bridge] HarmonyMethod string-type resolver installed.");
            }
            catch (Exception ex)
            {
                logger.LogWarning("[lan-bridge] HarmonyMethod resolver failed: " + ex.Message);
            }
        }

        private static bool GetDeclaringTypePrefix(HarmonyMethod __instance, ref Type __result)
        {
            try
            {
                var t = _hmDeclaringTypeField.GetValue(__instance) as Type;
                if (t != null) { __result = t; return false; }
                var name = _hmQualifiedNameField.GetValue(__instance) as string;
                if (string.IsNullOrEmpty(name)) { __result = null; return false; }
                t = Type.GetType(name, false);
                if (t == null)
                {
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        try
                        {
                            t = asm.GetType(name, false);
                            if (t != null) break;
                        }
                        catch { }
                    }
                }
                if (t == null) return true;
                __result = t;
                return false;
            }
            catch
            {
                return true;
            }
        }

        private void Awake()
        {
            var dir = Path.GetDirectoryName(Info.Location);
            ApplyAssemblyNameFix(Logger);
            ServicesUrl = Config.Bind("Lan", "ServicesUrl", "http://127.0.0.1:18080/services.json",
                "LAN server services.json URL (http:// only allowed for loopback; use https:// + cert for LAN IP)");
            PartyId = Config.Bind("Lan", "PartyId", "lan", "Community server party id (X-Party-Server-Id)");
            GameVersion = Config.Bind("Lan", "GameVersion", "", "Optional version override for GameSettings path");

            if (string.IsNullOrWhiteSpace(ServicesUrl.Value) || !ServicesUrl.Value.Trim().EndsWith("/services.json", StringComparison.Ordinal))
            {
                Logger.LogError("[lan-bridge] Lan.ServicesUrl must end with /services.json; bridge disabled.");
                return;
            }

            try
            {
                var cfgPath = Path.Combine(dir, "quaxly-config.json");
                var json = "{\"Quaxly.PartyConnector\":{\"services\":\"" + EscapeJson(ServicesUrl.Value.Trim())
                    + "\",\"partyId\":\"" + EscapeJson(PartyId.Value ?? "lan") + "\"}}";
                File.WriteAllText(cfgPath, json);
                Environment.SetEnvironmentVariable("QUAXLY_PATCH_CONFIG", cfgPath);

                AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
                {
                    try
                    {
                        var simple = new AssemblyName(args.Name).Name + ".dll";
                        var candidate = Path.Combine(dir, simple);
                        return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
                    }
                    catch
                    {
                        return null;
                    }
                };

                var patchRuntimePath = Path.Combine(dir, "Quaxly.PatchRuntime.dll");
                var connectorPath = Path.Combine(dir, "Quaxly.PartyConnector.Core.dll");
                if (!File.Exists(patchRuntimePath) || !File.Exists(connectorPath))
                {
                    Logger.LogError("[lan-bridge] Quaxly.PatchRuntime.dll / Quaxly.PartyConnector.Core.dll not found next to plugin: " + dir);
                    return;
                }

                var patchRuntime = Assembly.LoadFrom(patchRuntimePath);
                var patchConfigType = patchRuntime.GetType("Quaxly.PatchRuntime.Config.PatchConfig");
                patchConfigType?.GetProperty("ConfigurationFilePath")?.SetValue(null, cfgPath, null);

                var connector = Assembly.LoadFrom(connectorPath);
                InstallHarmonyMethodResolver(Logger);
                var harmony = new Harmony("Quaxly.PartyConnector");
                ApplyPartyConnectorPatches(harmony, connector, Logger);
                var init = connector.GetTypes()
                    .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    .FirstOrDefault(m => m.GetCustomAttributes(true).Any(a => a.GetType().Name == "PatchInitAttribute"));
                if (init != null)
                {
                    Logger.LogInfo("[lan-bridge] invoking " + init.DeclaringType?.FullName + "." + init.Name);
                    init.Invoke(null, null);
                }
                Logger.LogInfo("[lan-bridge] PartyConnector loaded. services=" + ServicesUrl.Value.Trim() + " partyId=" + PartyId.Value);
            }
            catch (Exception ex)
            {
                if (ex is TargetInvocationException tie && tie.InnerException != null) ex = tie.InnerException;
                Logger.LogError("[lan-bridge] failed to load PartyConnector: " + ex);
            }
        }

        private static string EscapeJson(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}

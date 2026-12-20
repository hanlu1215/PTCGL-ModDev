using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using CardDatabase.DataAccess;
using CardDatabase.DataAccess.CardFormat;
using HarmonyLib;
using MatchLogic;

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
        internal ConfigEntry<bool> SyntheticCardData;

        private static Harmony _assemblyFixHarmony;
        private static ManualLogSource _bridgeLogger;
        private static bool _syntheticCardData = true;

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

        private static FieldInfo _authTokenField;
        private static FieldInfo _authStageField;
        private static MethodInfo _authorizeMethod;

        private static Type FindType(string fullName, string assemblyName)
        {
            try
            {
                var t = Type.GetType(fullName + ", " + assemblyName, false);
                if (t != null) return t;
            }
            catch { }
            try
            {
                var t = Assembly.Load(assemblyName).GetType(fullName, false);
                if (t != null) return t;
            }
            catch { }
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { var t = a.GetType(fullName, false); if (t != null) return t; } catch { }
            }
            return null;
        }

        /// <summary>
        /// PartyConnector only allows HTTP services for loopback URIs. This self-hosted
        /// LAN bridge explicitly allows plain HTTP for loopback/private-network hosts
        /// (user opted in for trusted LAN play) while keeping other hosts HTTPS-only.
        /// </summary>
        private static void InstallAllowHttpLanPatch(Harmony harmony, Assembly connector, ManualLogSource logger)
        {
            try
            {
                var clientType = connector.GetType("Quaxly.PartyConnector.Account.AccountClient", false);
                MethodInfo method = clientType == null ? null : clientType.GetMethod(
                    "CanSendCredentials",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(Uri) },
                    null);
                if (method == null)
                {
                    logger.LogWarning("[lan-bridge] AccountClient.CanSendCredentials not found; LAN HTTP policy patch skipped.");
                    return;
                }
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(Plugin), nameof(AllowHttpLanCanSendCredentialsPrefix)));
                logger.LogInfo("[lan-bridge] LAN HTTP services policy patch installed (private networks only).");
            }
            catch (Exception ex)
            {
                logger.LogWarning("[lan-bridge] LAN HTTP policy patch failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static bool AllowHttpLanCanSendCredentialsPrefix(Uri uri, ref bool __result)
        {
            try
            {
                if (uri != null &&
                    string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                    IsPrivateLanHost(uri.Host))
                {
                    __result = true;
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static bool IsPrivateLanHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return false;
            host = host.Trim().Trim('[', ']');
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            IPAddress ip;
            if (!IPAddress.TryParse(host, out ip)) return false;
            try
            {
                if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            }
            catch { }
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var b = ip.GetAddressBytes();
                return b[0] == 10 ||
                       (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                       (b[0] == 192 && b[1] == 168) ||
                       (b[0] == 169 && b[1] == 254) ||
                       (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
            }
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal) return true;
                var b = ip.GetAddressBytes();
                return (b[0] & 0xFE) == 0xFC;
            }
            return false;
        }

        /// <summary>
        /// Equivalent of Quaxly's PlatformSetupPatch.AuthCallPatch (which needs HarmonyX 2.16's
        /// MethodType.Async): transpile PlatformRainierClient.Setup's async MoveNext so its
        /// IClient.AuthAsync(credential, authType, success, failure) call is replaced with
        /// PlatformSetupPatch.Authorize(..., ref setupCredential, stage). This binds the
        /// PartyAccountSession to the token holder, which the websocket open patch requires.
        /// </summary>
        private static void InstallAsyncAuthPatch(Harmony harmony, Assembly connector, ManualLogSource logger)
        {
            try
            {
                var platformType = FindType("RainierClientSDK.PlatformRainierClient", "RainierClientSDK");
                if (platformType == null) { logger.LogWarning("[lan-bridge] PlatformRainierClient not found; async auth patch skipped."); return; }
                var setup = platformType.GetMethod("Setup", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var attr = setup == null ? null : setup.GetCustomAttributes(typeof(System.Runtime.CompilerServices.AsyncStateMachineAttribute), false).OfType<System.Runtime.CompilerServices.AsyncStateMachineAttribute>().FirstOrDefault();
                var smType = attr != null ? attr.StateMachineType : null;
                if (smType == null) { logger.LogWarning("[lan-bridge] Setup async state machine not found; async auth patch skipped."); return; }
                var moveNext = smType.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                _authTokenField = smType.GetField("ptcsAccessToken", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                _authStageField = smType.GetField("stage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var psType = connector.GetType("Quaxly.PartyConnector.Patches.Services.PlatformSetupPatch");
                _authorizeMethod = psType == null ? null : psType.GetMethod("Authorize", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (moveNext == null || _authTokenField == null || _authStageField == null || _authorizeMethod == null)
                {
                    logger.LogWarning("[lan-bridge] async auth patch prerequisites missing (moveNext=" + (moveNext != null) + ", tokenField=" + (_authTokenField != null) + ", stageField=" + (_authStageField != null) + ", authorize=" + (_authorizeMethod != null) + ").");
                    return;
                }
                var transpiler = typeof(Plugin).GetMethod(nameof(AuthCallTranspiler), BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                harmony.Patch(moveNext, transpiler: new HarmonyMethod(transpiler));
                logger.LogInfo("[lan-bridge] Async AuthCall transpiler installed on " + smType.FullName + ".MoveNext");
            }
            catch (Exception ex)
            {
                if (ex is TargetInvocationException tie && tie.InnerException != null) ex = tie.InnerException;
                logger.LogWarning("[lan-bridge] async auth patch failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static IEnumerable<CodeInstruction> AuthCallTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            for (var i = 0; i < list.Count; i++)
            {
                var ci = list[i];
                if (ci.opcode != OpCodes.Callvirt && ci.opcode != OpCodes.Call) continue;
                var mi = ci.operand as MethodInfo;
                if (mi == null || mi.Name != "AuthAsync" || mi.GetParameters().Length != 4) continue;
                var replacement = new List<CodeInstruction>
                {
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Ldflda, _authTokenField),
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Ldfld, _authStageField),
                    new CodeInstruction(OpCodes.Call, _authorizeMethod)
                };
                // Copy branch labels without naming the System.Reflection.Emit.Label type
                // (not exposed by the netstandard reference assemblies used to compile).
                try
                {
                    var labelsProp = typeof(CodeInstruction).GetProperty("labels");
                    var srcLabels = labelsProp != null ? labelsProp.GetValue(ci, null) as System.Collections.IList : null;
                    var dstLabels = labelsProp != null ? labelsProp.GetValue(replacement[0], null) as System.Collections.IList : null;
                    if (srcLabels != null && dstLabels != null)
                    {
                        foreach (var l in srcLabels) dstLabels.Add(l);
                    }
                }
                catch { }
                list.RemoveAt(i);
                list.InsertRange(i, replacement);
                return list;
            }
            return list;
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
            _bridgeLogger = Logger;
            var dir = Path.GetDirectoryName(Info.Location);
            ApplyAssemblyNameFix(Logger);
            ServicesUrl = Config.Bind("Lan", "ServicesUrl", "https://172.25.5.156:19240/services.json",
                "LAN server services.json URL (http:// only allowed for loopback; use https:// + cert for LAN IP)");
            PartyId = Config.Bind("Lan", "PartyId", "lan", "Community server party id (X-Party-Server-Id)");
            GameVersion = Config.Bind("Lan", "GameVersion", "", "Optional version override for GameSettings path");
            SyntheticCardData = Config.Bind("Lan", "SyntheticCardData", true,
                "Generate simplified offline CardSource in the client (true for the built-in LAN server). Set false when the server serves real rainier-data card definitions via card-get-carddata.");
            _syntheticCardData = SyntheticCardData.Value;

            if (string.IsNullOrWhiteSpace(ServicesUrl.Value) || !ServicesUrl.Value.Trim().EndsWith("/services.json", StringComparison.Ordinal))
            {
                Logger.LogError("[lan-bridge] Lan.ServicesUrl must end with /services.json; bridge disabled.");
                return;
            }
            try
            {
                if (_syntheticCardData && ServerHasRealCardDefinitions(ServicesUrl.Value.Trim(), Logger))
                {
                    _syntheticCardData = false;
                    Logger.LogInfo("[lan-bridge] server provides real card definitions (rainier-data); synthetic offline CardSource disabled.");
                }
            }
            catch { }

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
                InstallAsyncAuthPatch(harmony, connector, Logger);
                InstallAllowHttpLanPatch(harmony, connector, Logger);
                InstallErrorDiagnostics(harmony, Logger);
                InstallStandardFormatDomesticMarksPatch(harmony, Logger);
                InstallTestDeckValidationPatch(harmony, Logger);
                InstallTimeTravelOffsetPatch(harmony, Logger);
                InstallOfflineCardDataPatch(harmony, Logger);
                OfflineAiTuning.Install(harmony, Logger);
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

        /// <summary>
        /// Mainland-China Standard format regulation marks are G/H/I/J. The official
        /// game/rules already allow H/I/J; the server patched rules-standard's
        /// validCardsForFormatQuery, and this hook also adds G-mark archetypes to the
        /// precomputed RulesFormat validation sets (validForFormat, card count, deck size,
        /// basic Pokemon and ACE SPEC rules) so G-mark cards pass deck validation.
        /// </summary>
        private static void InstallStandardFormatDomesticMarksPatch(Harmony harmony, ManualLogSource logger)
        {
            try
            {
                var rulesFormatType = FindType("SharedSDKUtils.DeckValidation.RulesFormat", "SharedLogicUtils");
                if (rulesFormatType == null) { logger.LogWarning("[lan-bridge] RulesFormat not found; G-mark standard patch skipped."); return; }
                MethodInfo build = null;
                foreach (var m in rulesFormatType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (m.Name == "BuildValidationData" && m.GetParameters().Length == 2) { build = m; break; }
                }
                if (build == null) { logger.LogWarning("[lan-bridge] RulesFormat.BuildValidationData not found; G-mark standard patch skipped."); return; }
                harmony.Patch(build, postfix: new HarmonyMethod(typeof(Plugin), nameof(RulesFormatBuildValidationPostfix)));
                logger.LogInfo("[lan-bridge] Standard domestic G-mark validation patch installed.");
            }
            catch (Exception ex)
            {
                if (ex is TargetInvocationException tie && tie.InnerException != null) ex = tie.InnerException;
                logger.LogWarning("[lan-bridge] G-mark standard patch failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static int _gMarkPatchLogged;

        private static void AddIntsToSet(object setObj, IEnumerable<int> values)
        {
            if (setObj == null) return;
            var add = setObj.GetType().GetMethod("Add", new[] { typeof(int) });
            if (add == null) return;
            foreach (var v in values) add.Invoke(setObj, new object[] { v });
        }

        private static void RulesFormatBuildValidationPostfix(object __instance, object[] __args)
        {
            try
            {
                var type = __instance.GetType();
                var format = type.GetField("format", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(__instance);
                if (format == null || format.ToString() != "STANDARD") return;
                var cardDb = __args != null && __args.Length > 0 ? __args[0] : null;
                if (cardDb == null) return;
                MethodInfo qMethod = null;
                foreach (var m in cardDb.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    var ps = m.GetParameters();
                    if (m.Name == "QueryCardDataSynchronous" && ps.Length >= 1 && ps[0].ParameterType == typeof(string)) { qMethod = m; break; }
                }
                if (qMethod == null) return;
                var qArgs = qMethod.GetParameters().Length >= 2
                    ? new object[] { "[Regulations symbol] like 'G'", false }
                    : new object[] { "[Regulations symbol] like 'G'" };
                var rows = qMethod.Invoke(cardDb, qArgs) as System.Collections.IEnumerable;
                if (rows == null) return;

                var allG = new HashSet<int>();
                var nonBasicG = new HashSet<int>();
                var basicG = new HashSet<int>();
                var aceG = new HashSet<int>();
                foreach (var row in rows)
                {
                    if (row == null) continue;
                    var rt = row.GetType();
                    var archObj = rt.GetProperty("ArchetypeID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(row, null);
                    if (archObj == null) continue;
                    int arch = Convert.ToInt32(archObj);
                    allG.Add(arch);
                    var fmtStr = rt.GetProperty("CardFormatString", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(row, null) as string ?? "";
                    var catObj = rt.GetProperty("Category", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(row, null);
                    int cat = catObj == null ? 0 : Convert.ToInt32(catObj);
                    // CardCategory.Pokemon = 1; format char '0' = Basic Stage, '=' = ACE SPEC.
                    if (cat == 1 && fmtStr.IndexOf('0') >= 0) basicG.Add(arch);
                    if (fmtStr.IndexOf('=') >= 0) aceG.Add(arch);
                    // Basic Energy is exempt from the 4-copy-per-name rule (format char 'R').
                    bool isBasicEnergy = fmtStr.IndexOf('R') >= 0;
                    try
                    {
                        var isBasicEnergyMethod = rt.GetMethod("IsBasicEnergy", BindingFlags.Instance | BindingFlags.Public | BindingFlags.IgnoreCase, null, Type.EmptyTypes, null);
                        if (isBasicEnergyMethod != null && isBasicEnergyMethod.ReturnType == typeof(bool))
                        {
                            isBasicEnergy = (bool)isBasicEnergyMethod.Invoke(row, null);
                        }
                    }
                    catch { }
                    if (!isBasicEnergy) nonBasicG.Add(arch);
                }
                if (allG.Count == 0) return;

                var validSet = type.GetField("validArchetypesForFormat", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(__instance);
                AddIntsToSet(validSet, allG);

                var bag = type.GetField("rulesWithQueryData", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(__instance) as System.Collections.IEnumerable;
                if (bag != null)
                {
                    foreach (var rw in bag)
                    {
                        if (rw == null) continue;
                        var rwt = rw.GetType();
                        var deckRule = rwt.GetField("deckRule", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(rw);
                        if (deckRule == null) continue;
                        var failReason = deckRule.GetType().GetField("failReason", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(deckRule);
                        var fr = failReason != null ? failReason.ToString() : "";
                        var ruleSet = rwt.GetField("_validArchetypes", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(rw);
                        if (fr == "MoreThanFourOfSameCard")
                        {
                            // Only non-basic-energy G-mark cards are subject to the 4-copy limit.
                            AddIntsToSet(ruleSet, nonBasicG);
                        }
                        else if (fr == "IncorrectDeckSize")
                        {
                            AddIntsToSet(ruleSet, allG);
                        }
                        else if (fr == "NoBasicPokemon")
                        {
                            AddIntsToSet(ruleSet, basicG);
                        }
                        else if (fr == "OnlyOneAceSpec")
                        {
                            AddIntsToSet(ruleSet, aceG);
                        }
                    }
                }
                if (System.Threading.Interlocked.Exchange(ref _gMarkPatchLogged, 1) == 0)
                {
                    BepInEx.Logging.Logger.CreateLogSource("lan-bridge-diag").LogInfo(
                        "[lan-bridge] Added domestic G-mark archetypes to Standard validation: all=" + allG.Count +
                        ", nonBasic=" + nonBasicG.Count + ", basic=" + basicG.Count + ", aceSpec=" + aceG.Count);
                }
            }
            catch (Exception ex)
            {
                BepInEx.Logging.Logger.CreateLogSource("lan-bridge-diag").LogWarning("[lan-bridge] G-mark validation postfix failed: " + ex.Message);
            }
        }

        /// <summary>
        /// In "Test Deck" (offline vs AI) the client rejects decks with cards outside the
        /// Standard format. Since all cards are unlocked on the LAN server, allow starting
        /// the test-deck flow for any 60-card deck; validation errors are ignored only when
        /// called from OfflineMatchInitiator so normal deck-editor diagnostics stay intact.
        /// </summary>
        private static void InstallTestDeckValidationPatch(Harmony harmony, ManualLogSource logger)
        {
            try
            {
                var mgr = FindType("DeckValidationManager", "TPCI.RainierClient");
                MethodInfo target = null;
                if (mgr != null)
                {
                    foreach (var m in mgr.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (m.Name == "ValidateDeckIgnoreUnowned" && m.GetParameters().Length == 3) { target = m; break; }
                    }
                }
                if (target == null) { logger.LogWarning("[lan-bridge] ValidateDeckIgnoreUnowned not found; test-deck validation bypass skipped."); return; }
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(Plugin), nameof(ValidateDeckIgnoreUnownedPrefix)));
                logger.LogInfo("[lan-bridge] Test-deck validation bypass installed.");
            }
            catch (Exception ex)
            {
                if (ex is TargetInvocationException tie && tie.InnerException != null) ex = tie.InnerException;
                logger.LogWarning("[lan-bridge] test-deck validation bypass failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static bool ValidateDeckIgnoreUnownedPrefix(object[] __args, ref bool __result)
        {
            try
            {
                var st = new System.Diagnostics.StackTrace(false);
                var frames = st.GetFrames();
                if (frames == null) return true;
                foreach (var f in frames)
                {
                    var m = f == null ? null : f.GetMethod();
                    var t = m == null ? null : m.DeclaringType;
                    while (t != null)
                    {
                        if (t.Name == "OfflineMatchInitiator" || t.Name.StartsWith("OfflineMatchInitiator", StringComparison.Ordinal))
                        {
                            __result = true;
                            return false;
                        }
                        t = t.DeclaringType;
                    }
                }
            }
            catch { /* fall through to original validation */ }
            return true;
        }

        private static void InstallTimeTravelOffsetPatch(Harmony harmony, ManualLogSource logger)
        {
            try
            {
                var mgr = FindType("CardDatabaseManager", "TPCI.RainierClient");
                var target = mgr == null ? null : mgr.GetMethod("GetTimeTravelOffset", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (target == null) { logger.LogWarning("[lan-bridge] CardDatabaseManager.GetTimeTravelOffset not found; craftable time patch skipped."); return; }
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(Plugin), nameof(CardDatabaseGetTimeTravelOffsetPrefix)));
                logger.LogInfo("[lan-bridge] Card database time-offset patch installed.");
            }
            catch (Exception ex)
            {
                if (ex is TargetInvocationException tie && tie.InnerException != null) ex = tie.InnerException;
                logger.LogWarning("[lan-bridge] time-offset patch failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        // The LAN server only replies to STOMP heartbeats after the first sync; if
        // ClientTimeProvider is still null, fall back to local UTC time instead of throwing.
        private static bool CardDatabaseGetTimeTravelOffsetPrefix(object __0, ref DateTimeOffset __result)
        {
            try
            {
                if (__0 != null)
                {
                    var prop = __0.GetType().GetProperty("ClientTimeProvider", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    var ctp = prop == null ? null : prop.GetValue(__0, null);
                    if (ctp != null) return true;
                }
            }
            catch { }
            __result = DateTimeOffset.UtcNow;
            return false;
        }

        private static void InstallOfflineCardDataPatch(Harmony harmony, ManualLogSource logger)
        {
            try
            {
                var t = FindType("RainierClientSDK.source.CardInfo.CardInfoQueries", "RainierClientSDK");
                MethodInfo target = null;
                if (t != null)
                {
                    foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (m.Name == "GetCardDataAsync" && m.GetParameters().Length == 2) { target = m; break; }
                    }
                }
                if (target == null) { logger.LogWarning("[lan-bridge] CardInfoQueries.GetCardDataAsync not found; offline test-deck data generator skipped."); return; }
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(Plugin), nameof(CardInfoQueriesGetCardDataPrefix)));
                logger.LogInfo("[lan-bridge] Offline test-deck CardSource generator installed.");
            }
            catch (Exception ex)
            {
                if (ex is TargetInvocationException tie && tie.InnerException != null) ex = tie.InnerException;
                logger.LogWarning("[lan-bridge] offline CardSource patch failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static bool ServerHasRealCardDefinitions(string servicesUrl, ManualLogSource logger)
        {
            try
            {
                var baseUrl = servicesUrl.Trim();
                if (baseUrl.EndsWith("/services.json", StringComparison.OrdinalIgnoreCase))
                {
                    baseUrl = baseUrl.Substring(0, baseUrl.Length - "/services.json".Length);
                }
                var infoUrl = baseUrl + "/api/lan/info";
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                var req = (HttpWebRequest)WebRequest.Create(infoUrl);
                req.Method = "GET";
                req.Timeout = 2500;
                req.ReadWriteTimeout = 2500;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                {
                    var text = reader.ReadToEnd();
                    return text.IndexOf("\"cardDefinitionsAvailable\":true", StringComparison.OrdinalIgnoreCase) >= 0 ||
                           text.IndexOf("\"cardDefinitionsAvailable\": true", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch (Exception ex)
            {
                if (logger != null) logger.LogInfo("[lan-bridge] card data probe failed: " + ex.Message);
                return false;
            }
        }

        private static bool CardInfoQueriesGetCardDataPrefix(List<string> cardIDs, ref Task<ReadOnlyCollection<CardSource>> __result)
        {
            if (!_syntheticCardData) return true;
            try
            {
                var list = BuildSyntheticCardSources(cardIDs);
                __result = Task.FromResult(new ReadOnlyCollection<CardSource>(list));
            }
            catch (Exception ex)
            {
                if (_bridgeLogger != null) _bridgeLogger.LogError("[lan-bridge] build offline CardSource failed: " + ex);
                __result = Task.FromResult(new ReadOnlyCollection<CardSource>(new List<CardSource>()));
            }
            return false;
        }

        private static readonly Dictionary<char, EnergyType> EnergyLetters = new Dictionary<char, EnergyType>
        {
            { 'C', EnergyType.Colorless }, { 'R', EnergyType.Fire }, { 'G', EnergyType.Grass },
            { 'W', EnergyType.Water }, { 'F', EnergyType.Fighting }, { 'Y', EnergyType.Fairy },
            { 'D', EnergyType.Darkness }, { 'L', EnergyType.Lightning }, { 'N', EnergyType.Dragon },
            { 'M', EnergyType.Metal }, { 'P', EnergyType.Psychic }
        };

        private static List<EnergyType> ParseEnergyTypes(string text)
        {
            var result = new List<EnergyType>();
            if (string.IsNullOrEmpty(text)) return result;
            var word = text.Trim();
            EnergyType parsed;
            if (word.Length > 1 && Enum.TryParse<EnergyType>(word, true, out parsed) && parsed != EnergyType.NONE)
            {
                result.Add(parsed);
                return result;
            }
            foreach (var raw in text)
            {
                var c = char.ToUpperInvariant(raw);
                EnergyType et;
                if (EnergyLetters.TryGetValue(c, out et) && !result.Contains(et)) result.Add(et);
            }
            return result;
        }

        private static string NormalizeEnergyCost(string cost)
        {
            if (string.IsNullOrEmpty(cost)) return "";
            if (cost.IndexOf('{') >= 0) return cost;
            var sb = new StringBuilder();
            foreach (var raw in cost)
            {
                var c = char.ToUpperInvariant(raw);
                if (EnergyLetters.ContainsKey(c)) sb.Append('{').Append(c).Append('}');
            }
            return sb.ToString();
        }

        private static int ParseDamageValue(string damage)
        {
            if (string.IsNullOrEmpty(damage)) return 0;
            var m = Regex.Match(damage, "\\d+");
            int v;
            if (m.Success && int.TryParse(m.Value, out v)) return Math.Max(0, Math.Min(v, 2000));
            return 0;
        }

        private static EntityGrouping OpponentActiveTarget()
        {
            var loc = new EntityLocation
            {
                category = EntityCategory.SelfOpponent,
                entityPositions = new List<EntityPosition> { EntityPosition.Active }
            };
            var grouping = new EntityGrouping
            {
                entityLocations = new List<EntityLocation> { loc },
                groupingSize = new AllNumberVariableTotal()
            };
            return grouping;
        }

        private static readonly (string Word, char Code)[] EnergyTypeWords = new[]
        {
            ("grass", 'G'), ("fire", 'R'), ("water", 'W'), ("lightning", 'L'), ("psychic", 'P'),
            ("fighting", 'F'), ("darkness", 'D'), ("metal", 'M'), ("fairy", 'Y'), ("dragon", 'N'), ("colorless", 'C')
        };

        private static List<char> ParseEnergyCardCodes(string cardTyping, string englishName)
        {
            var codes = new List<char>();
            var name = englishName ?? "";
            var m = Regex.Match(name, "\\{([A-Za-z])\\}");
            if (m.Success)
            {
                var c = char.ToUpperInvariant(m.Groups[1].Value[0]);
                if (EnergyLetters.ContainsKey(c)) codes.Add(c);
            }
            if (codes.Count == 0)
            {
                var lower = name.ToLowerInvariant();
                int bestIndex = int.MaxValue;
                char bestCode = '\0';
                foreach (var pair in EnergyTypeWords)
                {
                    var idx = lower.IndexOf(pair.Word, StringComparison.Ordinal);
                    if (idx >= 0 && idx < bestIndex)
                    {
                        bestIndex = idx;
                        bestCode = pair.Code;
                    }
                }
                if (bestCode != '\0') codes.Add(bestCode);
            }
            if (codes.Count == 0 && !string.IsNullOrEmpty(cardTyping))
            {
                foreach (var raw in cardTyping)
                {
                    var c = char.ToUpperInvariant(raw);
                    if (EnergyLetters.ContainsKey(c) && !codes.Contains(c)) codes.Add(c);
                }
            }
            return codes;
        }

        private static CardSource BuildSyntheticCardSource(string cardId, CardDataRow row)
        {
            var card = new CardSource();
            card.cardSourceID = cardId;
            card.logicSourceID = cardId;
            if (row == null)
            {
                card.cardName = cardId;
                card.cardFormat = global::CardFormat.Pokemon;
                card.cardStage = global::CardStage.Basic;
                card.evolvesFromBase = new List<string> { cardId };
                card.hp = 60;
                card.prizeValue = 1;
                card.cardTyping = new List<EnergyType> { EnergyType.Colorless };
                return card;
            }

            var flags = row.CardFormatFlags;
            var ff = FormatFlagsProvider.Default;
            card.cardArchetypeID = row.ArchetypeID.ToString();
            card.cardName = row.EnglishCardName ?? cardId;
            card.releaseDate = row.ReleaseDate ?? "";
            card.cardGroupId = row.GroupID ?? "";
            card.evolvesFrom = row.EvolvesFrom ?? "";
            card.hp = row.HP;
            card.retreatCost = row.RetreatCost;
            card.weakness = ParseEnergyTypes(row.WeaknessType);
            card.weaknessAmt = row.WeaknessAmount;
            card.resistance = ParseEnergyTypes(row.ResistanceType);
            card.resistanceAmt = row.ResistanceAmount;
            card.prizeValue = row.CalculatePrizeCardValue();
            card.cardTyping = ParseEnergyTypes(row.CardTyping);

            var family = new List<string>();
            if (!string.IsNullOrEmpty(card.cardName)) family.Add(card.cardName);
            if (!string.IsNullOrEmpty(row.BaseEvolution) && !family.Contains(row.BaseEvolution)) family.Add(row.BaseEvolution);
            if (!string.IsNullOrEmpty(card.evolvesFrom) && !family.Contains(card.evolvesFrom)) family.Add(card.evolvesFrom);
            card.evolvesFromBase = family;
            if (!string.IsNullOrEmpty(row.EvolvesInto))
            {
                card.evolvesInto = row.EvolvesInto.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim()).Where(s => s.Length > 0).Distinct().ToList();
            }

            var props = new List<CardProperty>();
            if (flags.HasFlag(ff.GX)) props.Add(CardProperty.Gx);
            if (flags.HasFlag(ff.EX)) props.Add(CardProperty.ExUpper);
            if (flags.HasFlag(ff.ex)) props.Add(CardProperty.ExLower);
            if (flags.HasFlag(ff.V)) props.Add(CardProperty.V);
            if (flags.HasFlag(ff.VMAX)) props.Add(CardProperty.VMax);
            if (flags.HasFlag(ff.VSTAR)) props.Add(CardProperty.VStar);
            if (flags.HasFlag(ff.VUNION)) props.Add(CardProperty.VUnion);
            if (flags.HasFlag(ff.TagTeam)) props.Add(CardProperty.TagTeam);
            if (flags.HasFlag(ff.Radiant)) props.Add(CardProperty.Radiant);
            if (flags.HasFlag(ff.Tera)) props.Add(CardProperty.Tera);
            if (flags.HasFlag(ff.Mega)) props.Add(CardProperty.Mega);
            if (flags.HasFlag(ff.MegaEvolutionEx)) props.Add(CardProperty.MegaEvolutionEx);
            if (flags.HasFlag(ff.ACESPEC)) props.Add(CardProperty.AceSpec);
            if (flags.HasFlag(ff.BREAK)) props.Add(CardProperty.Break);
            if (flags.HasFlag(ff.PrismStar)) props.Add(CardProperty.PrismStar);
            card.cardProperties = props;

            bool isEnergy = row.IsBasicEnergy() || row.IsSpecialEnergy();
            bool isPokemon = row.IsPokemonCard();
            bool isTrainer = row.IsTrainerCard();

            if (row.IsBasicEnergy()) card.cardFormat = global::CardFormat.BasicEnergy;
            else if (row.IsSpecialEnergy()) card.cardFormat = global::CardFormat.SpecialEnergy;
            else if (isPokemon) card.cardFormat = global::CardFormat.Pokemon;
            else if (isTrainer)
            {
                if (flags.HasFlag(ff.Supporter)) card.cardFormat = global::CardFormat.TrainerSupporter;
                else if (flags.HasFlag(ff.Stadium)) card.cardFormat = global::CardFormat.TrainerStadium;
                else if (flags.HasFlag(ff.Tool)) card.cardFormat = global::CardFormat.TrainerTool;
                else if (flags.HasFlag(ff.ItemPokemon)) card.cardFormat = global::CardFormat.TrainerItemPokemon;
                else card.cardFormat = global::CardFormat.TrainerItem;
            }
            else card.cardFormat = global::CardFormat.TrainerItem;

            if (isPokemon)
            {
                if (flags.HasFlag(ff.Mega) || flags.HasFlag(ff.MegaEvolutionEx)) card.cardStage = global::CardStage.Mega;
                else if (flags.HasFlag(ff.VMAX)) card.cardStage = global::CardStage.VMax;
                else if (flags.HasFlag(ff.VUNION)) card.cardStage = global::CardStage.VUnion;
                else if (flags.HasFlag(ff.VSTAR)) card.cardStage = global::CardStage.VStar;
                else if (flags.HasFlag(ff.BREAK)) card.cardStage = global::CardStage.Break;
                else if (flags.HasFlag(ff.Stage2)) card.cardStage = global::CardStage.Stage2;
                else if (flags.HasFlag(ff.Stage1)) card.cardStage = global::CardStage.Stage1;
                else card.cardStage = global::CardStage.Basic;
            }
            else
            {
                card.cardStage = global::CardStage.NONE;
            }

            if (isEnergy)
            {
                if (card.cardFormat == global::CardFormat.SpecialEnergy)
                {
                    card.energyValues = BuildSpecialEnergyValues(card.cardName ?? row.EnglishCardName ?? "");
                    card.energySprite = SpecialEnergySprite(card.cardName ?? row.EnglishCardName ?? "");
                }
                else
                {
                    var codes = ParseEnergyCardCodes(row.CardTyping, card.cardName);
                    if (codes.Count == 0) codes.Add('C');
                    card.energyValues = codes.Select(c => new EnergyValue { value = "{" + c + "}" }).ToList();
                    EnergyType et = EnergyLetters[codes[0]];
                    if (card.cardTyping.Count == 0) card.cardTyping.Add(et);
                    card.energySprite = et.ToString();
                }
            }

            if (isPokemon)
            {
                var actions = new List<CardAction>();
                foreach (var info in row.GetActionInfos())
                {
                    if (info == null) continue;
                    var enAction = info.EnglishName ?? "";
                    if (enAction.IndexOf("[Ability]", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var ability = OfflineAbilityActions.Build(row, enAction, info.ActionSourceId.ToString(), cardId,
                            delegate(string msg) { if (_bridgeLogger != null) _bridgeLogger.LogWarning("[lan-bridge] " + msg); });
                        if (ability != null) actions.Add(ability);
                        continue;
                    }
                    var name = !string.IsNullOrEmpty(info.LocalizedName) ? info.LocalizedName : (!string.IsNullOrEmpty(info.EnglishName) ? info.EnglishName : "Attack");
                    int dmg = ParseDamageValue(info.Damage);
                    var attack = new CardAction();
                    attack.actionGuid = Guid.NewGuid().ToString();
                    attack.actionSourceID = info.ActionSourceId.ToString();
                    attack.actionName = name;
                    attack.actionType = ActionType.Attack;
                    attack.actionProperties = new List<ActionProperties> { ActionProperties.NormalAttack };
                    attack.energyCost = NormalizeEnergyCost(info.Cost);
                    attack.conditions = new List<ConditionalVariable>();
                    attack.subActions = new List<SubAction>
                    {
                        new ApplyDamage
                        {
                            damageValue = new SingleVariableTotal
                            {
                                value1 = new ExplicitNumberVariable { explicitValue = dmg }
                            },
                            target = OpponentActiveTarget(),
                            applyWeaknessActive = true,
                            applyResistanceActive = true,
                            applyWeaknessBench = false,
                            applyResistanceBench = false,
                            applyEffectsOpActive = true,
                            applyEffectsOpBench = true
                        },
                        new ResolveAttack()
                    };
                    actions.Add(attack);
                }
                card.useActions = actions;
            }
            else if (isTrainer && (card.cardFormat == global::CardFormat.TrainerItem ||
                                   card.cardFormat == global::CardFormat.TrainerItemPokemon ||
                                   card.cardFormat == global::CardFormat.TrainerSupporter))
            {
                card.useActions = OfflineTrainerActions.Build(row, cardId, delegate(string msg) { if (_bridgeLogger != null) _bridgeLogger.LogWarning("[lan-bridge] " + msg); });
            }
            else
            {
                card.useActions = new List<CardAction>();
            }

            card.passiveActions = new List<PassiveAction>();
            card.triggeredActions = new List<TriggeredAction>();
            card.attachTargets = new List<CardAttachTarget>();
            return card;
        }

        private static List<EnergyValue> BuildSpecialEnergyValues(string cardName)
        {
            var key = (cardName ?? "").Trim().ToLowerInvariant();
            const string everyType = "{G|R|W|L|P|F|D|M|Y}";
            if (key.Contains("luminous energy") || key.Contains("legacy energy"))
            {
                return new List<EnergyValue> { new EnergyValue { value = everyType } };
            }
            if (key.Contains("neo upper energy"))
            {
                var parentGrouping = new EntityGrouping
                {
                    entityLocations = new List<EntityLocation>
                    {
                        new EntityLocation { category = EntityCategory.Self, includeOnlyParents = true }
                    },
                    groupingSize = new AllNumberVariableTotal()
                };
                var stage2 = new CardConditional
                {
                    conditionalType = CardConditional.ConditionalType.MatchFilters,
                    player = EntityCategoryPlayerSubset.Both,
                    entityGrouping = parentGrouping,
                    comparisonFilters = new List<EntityFilter>
                    {
                        new CardFilter
                        {
                            filterType = CardFilter.CardFilterType.CardStage,
                            cardStages = new List<CardStage> { CardStage.Stage2 }
                        }
                    }
                };
                return new List<EnergyValue>
                {
                    new EnergyValue
                    {
                        conditions = new List<ConditionalVariable> { stage2 },
                        value = everyType + everyType
                    },
                    new EnergyValue { value = "{C}" }
                };
            }
            if (key.Contains("double turbo energy"))
            {
                return new List<EnergyValue> { new EnergyValue { value = "{C}{C}" } };
            }
            return new List<EnergyValue> { new EnergyValue { value = "{C}" } };
        }

        private static string SpecialEnergySprite(string cardName)
        {
            var key = (cardName ?? "").Trim().ToLowerInvariant();
            if (key.Contains("luminous energy")) return "Luminous";
            if (key.Contains("neo upper energy")) return "NeoUpper";
            if (key.Contains("legacy energy")) return "Legacy";
            if (key.Contains("double turbo energy")) return "DoubleTurbo";
            return "Special";
        }

        private static List<CardSource> BuildSyntheticCardSources(List<string> cardIDs)
        {
            var result = new List<CardSource>();
            if (cardIDs == null) return result;
            object mgr = null;
            MethodInfo tryGet = null;
            try
            {
                var mgrType = FindType("CardDatabaseManager", "TPCI.RainierClient");
                if (mgrType != null)
                {
                    for (Type t = mgrType; t != null && mgr == null; t = t.BaseType)
                    {
                        var p = t.GetProperty("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
                        if (p != null) { mgr = p.GetValue(null, null); break; }
                        var f = t.GetField("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                        if (f != null) { mgr = f.GetValue(null); break; }
                    }
                    if (mgr == null)
                    {
                        var all = UnityEngine.Resources.FindObjectsOfTypeAll(mgrType);
                        if (all != null && all.Length > 0) mgr = all[0];
                    }
                    tryGet = mgrType.GetMethod("TryGetCardFromDatabase", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }
            }
            catch (Exception ex)
            {
                if (_bridgeLogger != null) _bridgeLogger.LogWarning("[lan-bridge] card database lookup unavailable: " + ex.Message);
            }
            foreach (var id in cardIDs)
            {
                CardDataRow row = null;
                try
                {
                    if (mgr != null && tryGet != null)
                    {
                        row = tryGet.Invoke(mgr, new object[] { id }) as CardDataRow;
                    }
                }
                catch (Exception ex)
                {
                    if (_bridgeLogger != null) _bridgeLogger.LogWarning("[lan-bridge] card lookup failed for " + id + ": " + ex.Message);
                }
                result.Add(BuildSyntheticCardSource(id, row));
            }
            if (_bridgeLogger != null) _bridgeLogger.LogInfo("[lan-bridge] generated offline CardSource for " + result.Count + " requested cards");
            return result;
        }

        private static void InstallErrorDiagnostics(Harmony harmony, ManualLogSource logger)
        {
            try
            {
                var startupType = FindType("StartupScreenText", "TPCI.RainierClient");
                if (startupType == null) { logger.LogWarning("[lan-bridge] StartupScreenText not found; error diagnostics skipped."); return; }
                var show = startupType.GetMethod("ShowErrorPopup", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (show == null) { logger.LogWarning("[lan-bridge] ShowErrorPopup not found; error diagnostics skipped."); return; }
                harmony.Patch(show, prefix: new HarmonyMethod(typeof(Plugin), nameof(ShowErrorPopupPrefix)));
                var comType = FindType("ContentOverrideManager", "TPCI.RainierClient");
                var comInit = comType == null ? null : comType.GetMethod("Initialize", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (comInit != null) harmony.Patch(comInit, prefix: new HarmonyMethod(typeof(Plugin), nameof(ContentOverrideDiagPrefix)));
                logger.LogInfo("[lan-bridge] Startup error diagnostics installed (ContentOverrideManager=" + (comInit != null) + ").");
            }
            catch (Exception ex)
            {
                if (ex is TargetInvocationException tie && tie.InnerException != null) ex = tie.InnerException;
                logger.LogWarning("[lan-bridge] error diagnostics failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void ContentOverrideDiagPrefix()
        {
            var logger = BepInEx.Logging.Logger.CreateLogSource("lan-bridge-diag");
            try
            {
                var gseType = FindType("GameSettingsEndpoint", "TPCI.RainierClient");
                var gse = gseType?.GetProperty("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy)?.GetValue(null, null);
                var ctrl = gseType?.GetProperty("GameSettingsEndpointController", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(gse, null);
                string cp = null;
                if (ctrl != null)
                {
                    var getVal = ctrl.GetType().GetMethod("GetValue", new[] { typeof(string), typeof(string) });
                    cp = getVal?.Invoke(ctrl, new object[] { "contentpath", "" }) as string;
                }
                var gviType = FindType("GameVersionInfo", "TPCI.RainierClient");
                var gvi = gviType?.GetProperty("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy)?.GetValue(null, null);
                var env = gviType?.GetMethod("GetBaseServerEnv").Invoke(gvi, null);
                var envCp = env?.GetType().GetField("contentPath", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(env) as string;
                logger.LogWarning("[lan-diag] ContentOverride GetValue(contentpath)=" + (cp ?? "<null>") + " baseEnv.contentPath=" + (envCp ?? "<null>") + " gse=" + (gse != null) + " ctrl=" + (ctrl != null));
            }
            catch (Exception ex)
            {
                logger.LogWarning("[lan-diag] ContentOverrideDiag failed: " + ex);
            }
        }

        private static void ShowErrorPopupPrefix(string errorCode, string errorMessage)
        {
            try
            {
                var logger = BepInEx.Logging.Logger.CreateLogSource("lan-bridge-diag");
                logger.LogWarning("[lan-diag] ShowErrorPopup code=" + errorCode + " message=" + errorMessage);
                Type managerBase = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try { managerBase = asm.GetType("ManagerBase", false); if (managerBase != null) break; } catch { }
                }
                if (managerBase == null) { logger.LogWarning("[lan-diag] ManagerBase type not found"); return; }
                var hasErrorProp = managerBase.GetProperty("hasError", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var errorStringProp = managerBase.GetProperty("errorString", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var objs = UnityEngine.Resources.FindObjectsOfTypeAll(managerBase);
                logger.LogWarning("[lan-diag] managerBase=" + managerBase.Assembly.GetName().Name + " found=" + (objs == null ? -1 : objs.Length) + " stack=" + Environment.StackTrace);
                if (objs == null) return;
                foreach (var o in objs)
                {
                    if (o == null) continue;
                    var hasError = hasErrorProp != null && (bool)hasErrorProp.GetValue(o, null);
                    if (!hasError) continue;
                    var es = errorStringProp != null ? errorStringProp.GetValue(o, null) as string : null;
                    logger.LogWarning("[lan-diag] failed manager=" + o.GetType().FullName + " errorString=" + es);
                }
            }
            catch (Exception ex)
            {
                BepInEx.Logging.Logger.CreateLogSource("lan-bridge-diag").LogWarning("[lan-diag] dump failed: " + ex.Message);
            }
        }

        private static string EscapeJson(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}

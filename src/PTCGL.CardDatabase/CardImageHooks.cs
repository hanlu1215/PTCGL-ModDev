using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using BepInEx.Logging;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using PTCGL.Core;
using TPCI.AssetBundleSystem;
using UnityEngine;
using UnityEngine.Networking;

namespace PTCGL.CardDatabase
{
    /// <summary>
    /// Replaces English card-face image bundles with Chinese card-face bundles fetched from a
    /// localization manifest server (Quaxly.Localization ManifestServer format, Apache-2.0):
    ///   manifest: {manifestUrl}  (e.g. https://p-locale.mivm.cn/windows/manifest.json)
    ///     bundles.hash: { "me1_en_076": "&lt;md5-first-8-bytes base64url&gt;", ... }
    ///     bundles.content: "bundles/"
    ///   bundle: {manifestDir}/{content}{logicalName}
    ///
    /// Hooks AssetBundleManager.DownloadOrLoadFromCacheBundle (private): for card bundle names
    /// matching &lt;set&gt;_en_&lt;number&gt;[_t] it loads a cached/downloaded Chinese bundle and hands it
    /// to the game via bundleInfo.SetAssetBundle + loadedBundles registration. Any failure
    /// (manifest unreachable, bundle missing, hash mismatch, Unity load failure) falls back to
    /// the game's original loader, so English card images remain as fallback.
    /// </summary>
    public static class CardImageHooks
    {
        private static readonly Regex CardBundleNamePattern = new Regex(@"^[a-z0-9][a-z0-9.\-]*_en_\d{3,}(?:_t)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static ManualLogSource _log;
        private static ModPaths _paths;
        private static string _manifestUrl;
        private static bool _enabled;
        private static Harmony _harmony;
        private static MethodInfo _originalMethod;
        private static MethodInfo _prefixMethod;
        private static FieldInfo _loadedBundlesField;

        private static Dictionary<string, string> _manifestHashes;
        private static string _bundleBaseUrl;
        private static bool _manifestBusy;
        private static float _manifestRetryAfter = -1f;
        private static int _overrideCount;
        private static int _logCount;
        private static int _errorLogCount;
        private static int _genSeq;
        private static readonly Dictionary<string, int> PendingGenerations = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public static void Apply(Harmony harmony, ModPaths paths, ManualLogSource log, string manifestUrl, bool enabled)
        {
            _paths = paths;
            _log = log;
            _manifestUrl = (manifestUrl ?? string.Empty).Trim();
            _enabled = enabled && !string.IsNullOrEmpty(_manifestUrl);

            if (!_enabled)
            {
                log.LogInfo("[zh-CN] Card image localization disabled in config; English card images are kept.");
                return;
            }

            try
            {
                var type = typeof(AssetBundleManager);
                _originalMethod = AccessTools.Method(type, "DownloadOrLoadFromCacheBundle");
                _loadedBundlesField = AccessTools.Field(type, "loadedBundles");
                if (_originalMethod == null || _loadedBundlesField == null)
                {
                    log.LogWarning("[zh-CN] AssetBundleManager.DownloadOrLoadFromCacheBundle not found; card image localization skipped.");
                    _enabled = false;
                    return;
                }

                _harmony = harmony;
                _prefixMethod = typeof(CardImageHooks).GetMethod(nameof(DownloadOrLoadFromCacheBundlePrefix));
                harmony.Patch(
                    _originalMethod,
                    prefix: new HarmonyMethod(_prefixMethod));

                var cancelMethod = AccessTools.Method(typeof(AssetBundleObject), "CancelRestCall");
                if (cancelMethod != null)
                {
                    harmony.Patch(
                        cancelMethod,
                        prefix: new HarmonyMethod(typeof(CardImageHooks), nameof(CancelRestCallPrefix)));
                }

                log.LogInfo("[zh-CN] Card image localization enabled. manifest=" + _manifestUrl);
                log.LogInfo("[zh-CN] Patched AssetBundleManager.DownloadOrLoadFromCacheBundle");
            }
            catch (Exception ex)
            {
                _enabled = false;
                log.LogError("[zh-CN] Failed to patch AssetBundleManager for card images");
                log.LogError(ex);
            }
        }

        private static bool IsCardBundleName(string name)
        {
            return !string.IsNullOrEmpty(name) && CardBundleNamePattern.IsMatch(name);
        }

        public static bool DownloadOrLoadFromCacheBundlePrefix(AssetBundleManager __instance, AssetBundleObject bundleInfo, object[] __args, ref IEnumerator __result)
        {
            if (!_enabled || __instance == null || bundleInfo == null || __args == null || __args.Length < 5)
            {
                return true;
            }

            try
            {
                var name = bundleInfo.LocalizedBundleName;
                if (!IsCardBundleName(name))
                {
                    return true;
                }

                __result = CardBundleCoroutine(__instance, bundleInfo, __args, name);
                return false;
            }
            catch (Exception ex)
            {
                LogErrorOnce("prefix failed: " + ex.GetType().Name + ": " + ex.Message);
                return true;
            }
        }

        /// <summary>
        /// AssetBundleObject.CancelRestCall() calls assetBundleRest.Cancel() unconditionally. Our
        /// replacement path never creates an AssetBundleRestWorker, so assetBundleRest is null; guard
        /// the call (and mark the pending generation as cancelled so the coroutine discards its result).
        /// </summary>
        public static bool CancelRestCallPrefix(AssetBundleObject __instance)
        {
            if (__instance == null || __instance.assetBundleRest != null)
            {
                return true;
            }

            if (__instance.isLoading)
            {
                try
                {
                    var name = __instance.LocalizedBundleName;
                    if (!string.IsNullOrEmpty(name) && IsCardBundleName(name))
                    {
                        PendingGenerations.Remove(name);
                    }
                }
                catch { }
                __instance.isLoading = false;
            }

            return false;
        }

        private static bool IsCurrentSlot(IDictionary loadedBundles, AssetBundleObject bundleInfo, string name, int generation)
        {
            try
            {
                if (loadedBundles == null || !loadedBundles.Contains(name)) return false;
                if (!ReferenceEquals(loadedBundles[name], bundleInfo)) return false;
                int current;
                return PendingGenerations.TryGetValue(name, out current) && current == generation;
            }
            catch
            {
                return false;
            }
        }

        private static IEnumerator CardBundleCoroutine(AssetBundleManager manager, AssetBundleObject bundleInfo, object[] args, string name)
        {
            var loadedBundles = null as IDictionary;
            try { loadedBundles = _loadedBundlesField.GetValue(manager) as IDictionary; } catch { }

            var generation = Interlocked.Increment(ref _genSeq);
            PendingGenerations[name] = generation;
            bundleInfo.isLoading = true;
            if (loadedBundles != null)
            {
                try { loadedBundles[name] = bundleInfo; } catch { }
            }

            string cachePath = null;
            try { cachePath = Path.Combine(_paths.CardsCacheDir, name + ".bundle"); } catch { }

            string path = null;
            if (cachePath != null && File.Exists(cachePath))
            {
                path = cachePath;
            }
            else if (cachePath != null)
            {
                // -------- ensure manifest --------
                if (_manifestHashes == null && _manifestBusy)
                {
                    while (_manifestBusy)
                    {
                        yield return null;
                    }
                }

                if (_manifestHashes == null && !_manifestBusy && Time.realtimeSinceStartup >= _manifestRetryAfter)
                {
                    _manifestBusy = true;
                    UnityWebRequest manifestRequest = null;
                    try { manifestRequest = UnityWebRequest.Get(_manifestUrl); manifestRequest.timeout = 8; }
                    catch (Exception ex) { LogErrorOnce("manifest request creation failed: " + ex.GetType().Name); }

                    if (manifestRequest != null)
                    {
                        yield return manifestRequest.SendWebRequest();
                        try
                        {
                            ParseManifestResponse(manifestRequest);
                        }
                        catch (Exception ex)
                        {
                            LogErrorOnce("manifest parse failed: " + ex.GetType().Name);
                        }
                        try { manifestRequest.Dispose(); } catch { }
                    }

                    _manifestBusy = false;
                    if (_manifestHashes == null)
                    {
                        _manifestRetryAfter = Time.realtimeSinceStartup + 120f;
                        if (_log != null) _log.LogWarning("[zh-CN] Card image manifest unavailable; English card images are used for now.");
                    }
                }

                // -------- download Chinese bundle if listed --------
                string expectedHash = null;
                var baseUrl = _bundleBaseUrl;
                var listed = _manifestHashes != null && baseUrl != null && _manifestHashes.TryGetValue(name, out expectedHash);
                if (listed)
                {
                    byte[] downloaded = null;
                    var ok = false;
                    UnityWebRequest bundleRequest = null;
                    try { bundleRequest = UnityWebRequest.Get(baseUrl + name); bundleRequest.timeout = 8; }
                    catch (Exception ex) { LogErrorOnce("bundle request creation failed: " + ex.GetType().Name); }

                    if (bundleRequest != null)
                    {
                        yield return bundleRequest.SendWebRequest();
                        try
                        {
                            if (bundleRequest.result == UnityWebRequest.Result.Success && bundleRequest.downloadHandler != null)
                            {
                                var data = bundleRequest.downloadHandler.data;
                                if (data != null && data.Length > 0 && VerifyHash(data, expectedHash))
                                {
                                    downloaded = data;
                                    ok = true;
                                }
                                else
                                {
                                    if (_log != null) _log.LogWarning("[zh-CN] Chinese card image hash mismatch, keeping English: " + name);
                                }
                            }
                            else
                            {
                                LogErrorOnce("download failed for " + name + " (" + bundleRequest.responseCode + "); using English fallback");
                            }
                        }
                        catch (Exception ex)
                        {
                            LogErrorOnce("bundle download handling failed: " + ex.GetType().Name);
                        }
                        try { bundleRequest.Dispose(); } catch { }
                    }

                    if (ok && downloaded != null)
                    {
                        try
                        {
                            Directory.CreateDirectory(_paths.CardsCacheDir);
                            var tmp = cachePath + ".tmp";
                            File.WriteAllBytes(tmp, downloaded);
                            if (File.Exists(cachePath)) File.Delete(cachePath);
                            File.Move(tmp, cachePath);
                            path = cachePath;
                        }
                        catch (Exception ex)
                        {
                            LogErrorOnce("cache write failed: " + ex.GetType().Name);
                        }
                    }
                }
            }

            // -------- open bundle and hand to the game --------
            if (path != null)
            {
                AssetBundleCreateRequest loadRequest = null;
                try { loadRequest = AssetBundle.LoadFromFileAsync(path); }
                catch (Exception ex) { LogErrorOnce("AssetBundle.LoadFromFileAsync failed: " + ex.GetType().Name); }

                if (loadRequest != null)
                {
                    yield return loadRequest;
                    AssetBundle bundle = null;
                    try { bundle = loadRequest.assetBundle; } catch { }
                    if (bundle != null)
                    {
                        if (!IsCurrentSlot(loadedBundles, bundleInfo, name, generation))
                        {
                            // The request was cancelled/unloaded while we were downloading; discard.
                            try { bundle.Unload(true); } catch { }
                            yield break;
                        }

                        PendingGenerations.Remove(name);
                        bundleInfo.isLoading = false;
                        bundleInfo.SetAssetBundle(bundle);
                        var count = Interlocked.Increment(ref _overrideCount);
                        if (Interlocked.Increment(ref _logCount) <= 8 || count % 100 == 1)
                        {
                            if (_log != null) _log.LogInfo("[zh-CN] Chinese card image loaded: " + name + " (total " + count + ")");
                        }
                        yield break;
                    }

                    if (_log != null) _log.LogWarning("[zh-CN] Chinese card image bundle failed to load, removing cache: " + name);
                    try { File.Delete(path); } catch { }
                }
            }

            // -------- fallback: run the game's original loader (English card image) --------
            int pendingGen;
            if (PendingGenerations.TryGetValue(name, out pendingGen) && pendingGen == generation)
            {
                PendingGenerations.Remove(name);
            }
            try
            {
                if (loadedBundles != null && loadedBundles.Contains(name))
                {
                    loadedBundles.Remove(name);
                }
            }
            catch { }
            bundleInfo.isLoading = false;

            IEnumerator original = null;
            // Invoking the MethodInfo while our prefix is still attached would re-enter the
            // Harmony wrapper recursively. DownloadOrLoadFromCacheBundle is an iterator method, so
            // its body does not run during this call: detach our prefix only for the stub call
            // that creates the English loader's enumerator, then re-attach it immediately.
            try
            {
                if (_harmony != null && _prefixMethod != null)
                {
                    _harmony.Unpatch(_originalMethod, _prefixMethod);
                }
                try
                {
                    original = _originalMethod.Invoke(manager, args) as IEnumerator;
                }
                finally
                {
                    if (_harmony != null && _prefixMethod != null)
                    {
                        _harmony.Patch(_originalMethod, prefix: new HarmonyMethod(_prefixMethod));
                    }
                }
            }
            catch (Exception ex) { LogErrorOnce("original loader invoke failed: " + ex.GetType().Name + ": " + ex.Message); }

            if (original == null)
            {
                yield break;
            }

            while (true)
            {
                bool moved = false;
                bool failed = false;
                try { moved = original.MoveNext(); }
                catch (Exception ex)
                {
                    failed = true;
                    LogErrorOnce("original loader failed: " + ex.GetType().Name + ": " + ex.Message);
                }

                if (failed || !moved)
                {
                    yield break;
                }

                yield return original.Current;
            }
        }

        private static void ParseManifestResponse(UnityWebRequest request)
        {
            if (request == null || request.result != UnityWebRequest.Result.Success || request.downloadHandler == null)
            {
                return;
            }

            var data = request.downloadHandler.data;
            if (data == null || data.Length == 0)
            {
                return;
            }

            var json = Encoding.UTF8.GetString(data);
            var root = JObject.Parse(json);
            var bundles = root["bundles"] as JObject;
            var hashObj = bundles != null ? bundles["hash"] as JObject : null;
            var content = (bundles != null ? (string)bundles["content"] : null) ?? "bundles/";
            if (hashObj == null)
            {
                return;
            }

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in hashObj.Properties())
            {
                var value = prop.Value != null ? prop.Value.ToString() : null;
                if (!string.IsNullOrEmpty(value))
                {
                    map[prop.Name] = value;
                }
            }

            var slash = _manifestUrl.LastIndexOf('/');
            var dir = slash >= 0 ? _manifestUrl.Substring(0, slash + 1) : _manifestUrl;
            var baseUrl = dir + content.TrimStart('/');
            if (!baseUrl.EndsWith("/", StringComparison.Ordinal))
            {
                baseUrl += "/";
            }

            _bundleBaseUrl = baseUrl;
            _manifestHashes = map;
            if (_log != null) _log.LogInfo("[zh-CN] Card image manifest loaded: " + map.Count + " bundles.");
        }

        private static bool VerifyHash(byte[] data, string expected)
        {
            try
            {
                using (var md5 = MD5.Create())
                {
                    var hash = md5.ComputeHash(data);
                    var first = new byte[8];
                    Array.Copy(hash, first, 8);
                    var text = Convert.ToBase64String(first).Replace('+', '-').Replace('/', '_').TrimEnd('=');
                    return string.Equals(text, expected, StringComparison.Ordinal);
                }
            }
            catch
            {
                return false;
            }
        }

        private static void LogErrorOnce(string message)
        {
            if (Interlocked.Increment(ref _errorLogCount) <= 6 && _log != null)
            {
                _log.LogWarning("[zh-CN] card image: " + message);
            }
        }

        /// <summary>
        /// Diagnostic used by the Diagnostics.CardImageSelfTestBundle setting: exercises the same
        /// manifest fetch, bundle download, hash verification, cache write and Unity AssetBundle
        /// load used by the runtime hook, without needing to navigate to a card in the UI.
        /// </summary>
        public static IEnumerator SelfTestCoroutine(MonoBehaviour host, string bundleName)
        {
            if (!_enabled || string.IsNullOrEmpty(bundleName))
            {
                yield break;
            }

            yield return host.StartCoroutine(ManifestSelfTestCoroutine(bundleName));
        }

        public static IEnumerator ManifestSelfTestCoroutine(string bundleName)
        {

            _log.LogInfo("[zh-CN] card image self-test: requesting manifest");
            var manifestRequest = UnityWebRequest.Get(_manifestUrl);
            manifestRequest.timeout = 15;
            yield return manifestRequest.SendWebRequest();
            var manifestOk = manifestRequest.result == UnityWebRequest.Result.Success;
            if (manifestOk)
            {
                try { ParseManifestResponse(manifestRequest); }
                catch (Exception ex)
                {
                    manifestOk = false;
                    _log.LogWarning("[zh-CN] card image self-test: manifest parse failed: " + ex.Message);
                }
            }
            else
            {
                _log.LogWarning("[zh-CN] card image self-test: manifest request failed: " + manifestRequest.error);
            }
            manifestRequest.Dispose();
            if (!manifestOk || _manifestHashes == null || _bundleBaseUrl == null)
            {
                _log.LogWarning("[zh-CN] card image self-test: FAILED (manifest)");
                yield break;
            }

            string expectedHash = null;
            if (!_manifestHashes.TryGetValue(bundleName, out expectedHash))
            {
                _log.LogWarning("[zh-CN] card image self-test: bundle not in manifest: " + bundleName);
                yield break;
            }

            var url = _bundleBaseUrl + bundleName;
            _log.LogInfo("[zh-CN] card image self-test: downloading " + url);
            var request = UnityWebRequest.Get(url);
            request.timeout = 15;
            yield return request.SendWebRequest();
            byte[] data = null;
            if (request.result == UnityWebRequest.Result.Success && request.downloadHandler != null)
            {
                data = request.downloadHandler.data;
            }
            else
            {
                _log.LogWarning("[zh-CN] card image self-test: download failed: " + request.error);
            }
            request.Dispose();
            if (data == null || data.Length == 0)
            {
                _log.LogWarning("[zh-CN] card image self-test: FAILED (download)");
                yield break;
            }

            if (!VerifyHash(data, expectedHash))
            {
                _log.LogWarning("[zh-CN] card image self-test: FAILED (hash mismatch)");
                yield break;
            }
            _log.LogInfo("[zh-CN] card image self-test: hash ok, bytes=" + data.Length);

            var cachePath = Path.Combine(_paths.CardsCacheDir, bundleName + ".bundle");
            try
            {
                Directory.CreateDirectory(_paths.CardsCacheDir);
                File.WriteAllBytes(cachePath, data);
            }
            catch (Exception ex)
            {
                _log.LogWarning("[zh-CN] card image self-test: FAILED (cache write: " + ex.GetType().Name + ")");
                yield break;
            }

            var loadRequest = AssetBundle.LoadFromFileAsync(cachePath);
            yield return loadRequest;
            var bundle = loadRequest.assetBundle;
            if (bundle == null)
            {
                _log.LogWarning("[zh-CN] card image self-test: FAILED (bundle load)");
                yield break;
            }

            string[] names = null;
            try { names = bundle.GetAllAssetNames(); } catch { }
            _log.LogInfo("[zh-CN] card image self-test: PASSED, bundle loaded, assets=" + (names == null ? 0 : names.Length) +
                (names != null && names.Length > 0 ? " first=" + names[0] : string.Empty));
            try { bundle.Unload(true); } catch { }
        }

        /// <summary>
        /// Diagnostic second stage: once the game's AssetBundleManager has its manifest loaded,
        /// request the bundle through the real LoadAssetBundle path so the Harmony hook itself is
        /// exercised end to end (slot registration, Chinese bundle handoff, completion).
        /// </summary>
        public static IEnumerator ManagerSelfTestCoroutine(MonoBehaviour host, string bundleName)
        {
            if (!_enabled)
            {
                yield break;
            }

            var deadline = Time.realtimeSinceStartup + 120f;
            AssetBundleManager manager = null;
            IDictionary available = null;
            while (Time.realtimeSinceStartup < deadline)
            {
                try
                {
                    manager = AssetBundleManager.instance;
                    if (manager != null)
                    {
                        var field = AccessTools.Field(typeof(AssetBundleManager), "availableBundles");
                        available = field != null ? field.GetValue(manager) as IDictionary : null;
                        if (available != null && available.Contains(bundleName))
                        {
                            break;
                        }
                    }
                }
                catch { }
                yield return null;
            }

            if (manager == null || available == null || !available.Contains(bundleName))
            {
                _log.LogWarning("[zh-CN] card image self-test: manager stage skipped (bundle not in game's availableBundles: " + bundleName + ")");
                yield break;
            }

            IEnumerator routine = null;
            try
            {
                var loadParamsType = typeof(AssetBundleManager).GetNestedType("LoadParams", BindingFlags.Public);
                var loadParams = Activator.CreateInstance(loadParamsType);
                loadParamsType.GetField("bundleName").SetValue(loadParams, bundleName);
                loadParamsType.GetField("keepAlive").SetValue(loadParams, false);
                loadParamsType.GetField("timeoutInSeconds").SetValue(loadParams, 30);
                var loadMethod = AccessTools.Method(typeof(AssetBundleManager), "LoadAssetBundle", new[] { loadParamsType });
                routine = loadMethod.Invoke(manager, new[] { loadParams }) as IEnumerator;
            }
            catch (Exception ex)
            {
                _log.LogWarning("[zh-CN] card image self-test: manager stage setup failed: " + ex.GetType().Name + ": " + ex.Message);
                yield break;
            }

            if (routine == null)
            {
                _log.LogWarning("[zh-CN] card image self-test: manager stage could not start LoadAssetBundle");
                yield break;
            }

            _log.LogInfo("[zh-CN] card image self-test: calling game LoadAssetBundle(" + bundleName + ")");
            yield return host.StartCoroutine(routine);

            var stillLoading = true;
            var waitUntil = Time.realtimeSinceStartup + 15f;
            AssetBundle result = null;
            while (Time.realtimeSinceStartup < waitUntil)
            {
                try
                {
                    var info = available[bundleName];
                    var isLoading = (bool)info.GetType().GetField("isLoading").GetValue(info);
                    result = info.GetType().GetMethod("GetAssetBundle").Invoke(info, null) as AssetBundle;
                    stillLoading = isLoading;
                    if (!isLoading && result != null)
                    {
                        break;
                    }
                }
                catch { }
                yield return null;
            }

            if (result != null && !stillLoading)
            {
                string[] names = null;
                try { names = result.GetAllAssetNames(); } catch { }
                _log.LogInfo("[zh-CN] card image self-test: MANAGER STAGE PASSED, bundle handed to game, assets=" + (names == null ? 0 : names.Length));
            }
            else
            {
                _log.LogWarning("[zh-CN] card image self-test: MANAGER STAGE FAILED, bundle not handed to game");
            }
        }
    }
}

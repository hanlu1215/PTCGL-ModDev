using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using PTCGL.CardDatabase;
using PTCGL.Core;
using PTCGL.Localization;
using PTCGL.Updater;
using UnityEngine;

namespace PTCGL.Plugin
{
    /// <summary>
    /// BepInEx 5 entry point for the Simplified Chinese mod.
    ///
    /// Flow (after Quaxly.Localization's proven approach for game 1.45.x / Unity 6000.3):
    ///  1. Load translations/zh-CN/ui.json + cards.json from the plugin folder.
    ///  2. Apply the non-ASCII install-path workaround (Mono AssemblyName.Create).
    ///  3. Patch LocalizationManager.ReplaceLocTable / StartupLocalization.GetString /
    ///     LanguageSelect.Initialize and BytesCardDataTableProvider.GetCardDataTable.
    ///  4. On the first scene load, load the bundled Chinese TMP font and attach it as
    ///     fallback. Text localization is gated on that font being available; without it
    ///     the game remains entirely in English (never blank/box text).
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "ptcgl.zh-cn.mod";
        public const string PluginName = "PTCGL Simplified Chinese Mod";
        public const string PluginVersion = "0.3.9";

        public static Plugin Instance { get; private set; }
        public static ManualLogSource Log { get; private set; }
        public static ModPaths Paths { get; private set; }
        public static TranslationStore Store { get; private set; }
        public static UntranslatedCollector UntranslatedUi { get; private set; }
        public static UntranslatedCollector TokenMismatchUi { get; private set; }
        public static GameInfo Game { get; private set; }
        public static LocalizationState Localization { get; private set; }

        internal ConfigEntry<bool> EnableUiLocalization;
        internal ConfigEntry<bool> EnableCardLocalization;
        internal ConfigEntry<bool> LogUntranslatedText;
        internal ConfigEntry<string> ProxyUrl;
        internal ConfigEntry<string> NoProxy;
        internal ConfigEntry<bool> EnableCardImageLocalization;
        internal ConfigEntry<string> CardImageManifestUrl;
        internal ConfigEntry<string> CardImageSelfTestBundle;

        private Harmony _harmony;
        private float _nextFlushAt;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            var pluginDir = Path.GetDirectoryName(Info.Location);
            Paths = new ModPaths(pluginDir);
            Game = GameInfo.Detect();

            EnableUiLocalization = Config.Bind("General", "EnableUiLocalization", true, "Translate UI strings using translations/zh-CN/ui.json (requires the bundled Chinese font)");
            EnableCardLocalization = Config.Bind("General", "EnableCardLocalization", true, "Translate card names/attacks using translations/zh-CN/cards.json (requires the bundled Chinese font)");
            LogUntranslatedText = Config.Bind("Diagnostics", "LogUntranslatedText", true, "Export untranslated/stale UI keys into untranslated/ for translation maintenance");
            ProxyUrl = Config.Bind("Network", "ProxyUrl", "", "Optional HTTP proxy for the game process, e.g. http://127.0.0.1:7890. Empty = disabled. Restart the game after changing.");
            NoProxy = Config.Bind("Network", "NoProxy", "", "Optional comma-separated hostnames that bypass the proxy, e.g. cdn.studio-prod.pokemon.com. Restart the game after changing.");
            EnableCardImageLocalization = Config.Bind("CardImages", "EnableCardImageLocalization", true, "Replace English card-face image bundles with Chinese card images from CardImageManifestUrl (falls back to English on failure).");
            CardImageManifestUrl = Config.Bind("CardImages", "CardImageManifestUrl", "https://p-locale.mivm.cn/windows/manifest.json", "Manifest URL of a Quaxly.Localization-compatible manifest server (or your NAS). Windows platform manifest path.");
            CardImageSelfTestBundle = Config.Bind("Diagnostics", "CardImageSelfTestBundle", "", "Diagnostic only: if set (e.g. me1_en_076), download/verify/load that Chinese card image bundle once at startup and log the result.");

            if (Paths.IsDisabled)
            {
                // "Vanilla" switch: no proxy, no patches, no translation. BepInEx itself stays loaded
                // but this plugin does nothing until the disabled marker is removed.
                Log.LogInfo("[zh-CN] disabled marker found; plugin is disabled.");
                return;
            }

            // Apply early (before game managers perform network requests). Off unless configured.
            var proxyApplied = false;
            try
            {
                proxyApplied = ProxyConfig.Apply(ProxyUrl.Value, NoProxy.Value, Log);
            }
            catch (Exception ex)
            {
                Log.LogWarning("[zh-CN] Proxy setup failed: " + ex.GetType().Name);
            }

            try
            {
                Store = TranslationStore.Load(Paths);
            }
            catch (Exception ex)
            {
                Log.LogError("[zh-CN] Failed to load translations from " + Paths.LocaleDir + "; running in English fallback mode.");
                Log.LogError(ex);
                Store = TranslationStore.Empty(Paths);
            }

            UntranslatedUi = LogUntranslatedText.Value ? new UntranslatedCollector(Paths.UntranslatedUiFile) : null;
            TokenMismatchUi = LogUntranslatedText.Value ? new UntranslatedCollector(Paths.TokenMismatchUiFile) : null;

            Log.LogInfo("[zh-CN] " + PluginName + " v" + PluginVersion + " starting");
            Log.LogInfo("[zh-CN] game=" + Game.GameVersion + " unity=" + Game.UnityVersion + " platform=" + Game.Platform);
            Log.LogInfo("[zh-CN] pluginDir=" + Paths.PluginDir);
            Log.LogInfo("[zh-CN] translations: uiKeys=" + Store.UiKeyCount + ", cards=" + Store.CardCount + ", generatedAt=" + Store.TranslationVersion);

            _harmony = new Harmony(PluginGuid);

            // Required on this game because the default install path contains non-ASCII
            // characters ("Pokémon"); Harmony/MonoMod calls Assembly.GetName() while
            // compiling patch wrappers. Kept active for the whole session (as upstream does).
            AssemblyNameFix.Apply(Log);

            if (proxyApplied)
            {
                NetworkProbePatch.Apply(_harmony, Log, true);
                ProxyStacksPatch.Apply(_harmony, Log);
            }

            if (EnableUiLocalization.Value)
            {
                Localization = new LocalizationState(Store, Paths, Log, UntranslatedUi, TokenMismatchUi);
                LocalizationHooks.Apply(_harmony, Localization, Log);
            }
            else
            {
                Log.LogInfo("[zh-CN] UI localization disabled in config.");
            }

            if (EnableCardLocalization.Value)
            {
                CardDatabaseHooks.Apply(_harmony, Store, Log, () => Localization != null && Localization.AllowsCardLocalization);
            }
            else
            {
                Log.LogInfo("[zh-CN] Card localization disabled in config.");
            }

            try
            {
                CardImageHooks.Apply(_harmony, Paths, Log, CardImageManifestUrl.Value, EnableCardImageLocalization.Value);
                if (!string.IsNullOrWhiteSpace(CardImageSelfTestBundle.Value))
                {
                    var selfTestBundle = CardImageSelfTestBundle.Value.Trim();
                    StartCoroutine(CardImageHooks.ManifestSelfTestCoroutine(selfTestBundle));
                    StartCoroutine(CardImageHooks.ManagerSelfTestCoroutine(this, selfTestBundle));
                }
            }
            catch (Exception ex)
            {
                Log.LogError("[zh-CN] Card image localization setup failed");
                Log.LogError(ex);
            }

            Log.LogInfo("[zh-CN] startup complete.");

            try
            {
                VersionReporter.Report(Game, Store, Paths, Log, PluginVersion);
            }
            catch (Exception ex)
            {
                Log.LogWarning("[zh-CN] Version report failed: " + ex.Message);
            }
        }

        private void Update()
        {
            try
            {
                Localization?.Tick();

                if (Time.unscaledTime >= _nextFlushAt)
                {
                    _nextFlushAt = Time.unscaledTime + 5f;
                    if ((UntranslatedUi != null && UntranslatedUi.HasPending) || (TokenMismatchUi != null && TokenMismatchUi.HasPending))
                    {
                        UntranslatedUi?.Flush();
                        TokenMismatchUi?.Flush();
                    }
                }
            }
            catch
            {
                // never let diagnostics affect the game loop
            }
        }

        private void OnApplicationQuit()
        {
            UntranslatedUi?.Flush();
            TokenMismatchUi?.Flush();
        }

        private void OnDestroy()
        {
            // IMPORTANT: do NOT call _harmony.UnpatchSelf() here.
            // GameManager.RestartProject (the "Retry" button after a startup error) destroys every
            // GameObject in the scene, including BepInEx's manager object and therefore this plugin
            // component. Unpatching there would silently remove every translation for the rest of the
            // session (UI reverting to English after Retry). Harmony patches, the font bundle and the
            // static LocalizationState stay valid without the component; only flush diagnostics here.
            try
            {
                UntranslatedUi?.Flush();
                TokenMismatchUi?.Flush();
            }
            catch
            {
                // never throw during teardown
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BepInEx.Logging;
using PTCGL.Core;
using PTCGL.Localization.Fonts;
using TPCI.Localization;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PTCGL.Localization
{
    /// <summary>
    /// Runtime state and flow for UI/startup localization and font installation.
    ///
    /// Architecture follows Quaxly.Localization (Apache-2.0, docs/runtime-flow.md):
    ///  - Translations are overlaid into the game's own localization tables via
    ///    LocalizationManager.ReplaceLocTable postfix (only keys already in the table,
    ///    only when the current language is "en", token-checked against the English text).
    ///  - StartupLocalization.GetString is postfixed for the startup/language-select strings.
    ///  - All text localization is gated on a usable Chinese TMP font bundle: the game's
    ///    fonts have no CJK glyphs, so applying Chinese without the font would render boxes
    ///    or nothing at all. If the font bundle fails to load, everything stays English.
    /// </summary>
    public sealed class LocalizationState
    {
        private const double FontSweepIntervalSeconds = 5.0;

        private readonly TranslationStore _store;
        private readonly ModPaths _paths;
        private readonly ManualLogSource _log;
        private readonly UntranslatedCollector _untranslatedUi;
        private readonly UntranslatedCollector _tokenMismatchUi;
        private readonly object _tablesGate = new object();
        private readonly List<LocalizationData.LocTable> _englishTables = new List<LocalizationData.LocTable>();
        private readonly Stopwatch _sinceSweep = Stopwatch.StartNew();

        private volatile string _language;
        private volatile bool _fontAvailable;
        private FontInstaller _fontInstaller;
        private bool _firstSceneHandled;
        private bool _knownTablesOverlaid;

        public static LocalizationState Current { get; private set; }

        public LocalizationState(TranslationStore store, ModPaths paths, ManualLogSource log, UntranslatedCollector untranslatedUi, UntranslatedCollector tokenMismatchUi)
        {
            _store = store;
            _paths = paths;
            _log = log;
            _untranslatedUi = untranslatedUi;
            _tokenMismatchUi = tokenMismatchUi;
            Current = this;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        public TranslationStore Store => _store;

        public ManualLogSource Log => _log;

        public bool FontAvailable => _fontAvailable;

        /// <summary>UI/startup translation is allowed only after the Chinese font was installed.</summary>
        public bool AllowsTextLocalization => _fontAvailable;

        /// <summary>Card table rewrite requires font availability and an English session.</summary>
        public bool AllowsCardLocalization => _fontAvailable && (string.IsNullOrEmpty(_language) || _language == GameLanguage.English);

        public void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            try
            {
                if (scene.IsValid() && scene.name.StartsWith("MainMenu", StringComparison.Ordinal))
                {
                    _log.LogInfo("[zh-CN] main menu scene loaded: " + scene.name);
                }

                if (!_firstSceneHandled)
                {
                    _firstSceneHandled = true;
                    TryInstallFont();
                }

                AttachFontFallbacks();
            }
            catch (Exception ex)
            {
                _log.LogError("[zh-CN] sceneLoaded handler failed: " + ex.GetType().FullName + ": " + ex.Message);
            }
        }

        /// <summary>Called from Plugin.Update (main thread) to attach fallbacks to newly loaded game fonts.</summary>
        public void Tick()
        {
            if (_fontInstaller == null)
            {
                return;
            }

            if (_sinceSweep.Elapsed.TotalSeconds < FontSweepIntervalSeconds)
            {
                return;
            }

            _sinceSweep.Restart();
            AttachFontFallbacks();
        }

        private void TryInstallFont()
        {
            var bundlePath = FontBundleFile.Resolve(_paths, out var error);
            if (error != null)
            {
                DecideFont(FontAvailability.Unavailable(error));
                return;
            }

            if (string.IsNullOrEmpty(bundlePath) || !File.Exists(bundlePath))
            {
                DecideFont(FontAvailability.Unavailable("font bundle file is missing"));
                return;
            }

            try
            {
                var availability = FontInstaller.TryInstall(bundlePath, _log, out var installer);
                if (installer != null)
                {
                    _fontInstaller = installer;
                    var attached = installer.AttachToLoadedFontAssets();
                    _log.LogInfo("[zh-CN] Chinese font bundle loaded; fallbacks attached to " + attached + " currently loaded TMP font assets.");
                }

                DecideFont(availability);
            }
            catch (Exception ex)
            {
                // Do not log the full exception message if it might contain the installation path;
                // the exception type and stack are still useful.
                _log.LogError("[zh-CN] Font bundle could not be installed: " + ex.GetType().FullName);
                _log.LogError(ex);
                DecideFont(FontAvailability.Unavailable(FontInstaller.BundleLoadFailedReason));
            }
        }

        private void DecideFont(FontAvailability availability)
        {
            _fontAvailable = availability.AllowsTextLocalization;

            if (_fontAvailable)
            {
                _log.LogInfo("[zh-CN] Font gate: Chinese font available; UI and card translations enabled.");
                ApplyTextsToKnownTables();
            }
            else
            {
                _log.LogInfo("[zh-CN] Font gate: no usable Chinese font (" + availability.Reason + "); translations are NOT applied, game stays in English.");
            }
        }

        private void AttachFontFallbacks()
        {
            if (_fontInstaller == null)
            {
                return;
            }

            var attached = _fontInstaller.AttachToLoadedFontAssets();
            if (attached > 0)
            {
                _log.LogInfo("[zh-CN] Chinese font fallback attached to " + attached + " newly loaded TMP font assets.");
            }
        }

        /// <summary>Called from LocalizationManager.ReplaceLocTable postfix (main thread).</summary>
        public void OnLocTableReplaced(string language, LocalizationData.LocTable table)
        {
            try
            {
                if (table == null)
                {
                    return;
                }

                _language = language ?? string.Empty;
                bool overlayNow;
                lock (_tablesGate)
                {
                    if (_language != GameLanguage.English)
                    {
                        _englishTables.Clear();
                        return;
                    }

                    // Main and fallback tables each pass through here; keep the latest two.
                    _englishTables.Remove(table);
                    _englishTables.Add(table);
                    if (_englishTables.Count > 2)
                    {
                        _englishTables.RemoveAt(0);
                    }

                    overlayNow = _knownTablesOverlaid;
                }

                if (overlayNow && _fontAvailable)
                {
                    OverlayTable(table);
                }
            }
            catch (Exception ex)
            {
                _log.LogError("[zh-CN] ReplaceLocTable postfix failed: " + ex.GetType().FullName + ": " + ex.Message);
            }
        }

        private void ApplyTextsToKnownTables()
        {
            if (!_fontAvailable)
            {
                return;
            }

            LocalizationData.LocTable[] tables;
            lock (_tablesGate)
            {
                if (_knownTablesOverlaid)
                {
                    return;
                }

                _knownTablesOverlaid = true;
                tables = _englishTables.ToArray();
            }

            foreach (var table in tables)
            {
                OverlayTable(table);
            }
        }

        private void OverlayTable(LocalizationData.LocTable table)
        {
            var counts = LocTableOverlay.Apply(
                table,
                table.AddOrReplace,
                _store.Ui,
                SpecialTexts.ForcedTexts,
                (key, en) => _untranslatedUi?.Record(key, en),
                (key, en) => _tokenMismatchUi?.Record(key, en));

            _log.LogInfo(
                "[zh-CN] Localization table overlaid: " + counts.Applied + " translated, "
                + counts.TokenMismatches + " kept English (token mismatch), "
                + counts.NotInTable + " translation keys not present in this game table.");

            // Flush right away: after a game "Restart" the plugin component may be destroyed,
            // so the Update-driven flush timer is not guaranteed to run again.
            _untranslatedUi?.Flush();
            _tokenMismatchUi?.Flush();
        }

        /// <summary>Called from StartupLocalization.GetString postfix.</summary>
        public bool TryTranslateStartupText(string locId, string original, out string translated)
        {
            if (!_fontAvailable)
            {
                translated = original;
                return false;
            }

            return StartupTextSelector.TryTranslate(
                locId, original, _store.Ui, BuiltInStartupTexts.Translations, SpecialTexts.ForcedTexts, out translated);
        }
    }
}

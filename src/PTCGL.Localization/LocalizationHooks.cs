using System;
using System.Collections.Generic;
using BepInEx.Logging;
using HarmonyLib;
using PTCGL.Core;
using TMPro;
using TPCI.Localization;

namespace PTCGL.Localization
{
    /// <summary>
    /// Harmony patches for UI text. The patch points and injection strategy mirror
    /// Quaxly.Localization Patches/ (Apache-2.0), verified against game 1.45.1 / Unity 6000.3.5f2.
    /// </summary>
    public static class LocalizationHooks
    {
        public static void Apply(Harmony harmony, LocalizationState state, ManualLogSource log)
        {
            Patch(harmony, log, "LocalizationManager.ReplaceLocTable",
                AccessTools.Method(typeof(LocalizationManager), "ReplaceLocTable",
                    new[] { typeof(LocalizationData.LocTable), typeof(Dictionary<string, string>) }),
                new HarmonyMethod(typeof(LocalizationHooks), nameof(ReplaceLocTablePostfix)));

            Patch(harmony, log, "StartupLocalization.GetString",
                AccessTools.Method(typeof(StartupLocalization), "GetString", new[] { typeof(string), typeof(string) }),
                new HarmonyMethod(typeof(LocalizationHooks), nameof(StartupGetStringPostfix)));

            Patch(harmony, log, "LanguageSelect.Initialize",
                AccessTools.Method(typeof(LanguageSelect), "Initialize"),
                new HarmonyMethod(typeof(LocalizationHooks), nameof(LanguageSelectPostfix)));
        }

        private static void Patch(Harmony harmony, ManualLogSource log, string name, System.Reflection.MethodBase target, HarmonyMethod postfix)
        {
            try
            {
                if (target == null)
                {
                    log.LogWarning("[zh-CN] Patch target not found: " + name);
                    return;
                }

                harmony.Patch(target, postfix: postfix);
                log.LogInfo("[zh-CN] Patched " + name);
            }
            catch (Exception ex)
            {
                log.LogError("[zh-CN] Failed to patch " + name);
                log.LogError(ex);
            }
        }

        /// <summary>
        /// LocalizationManager.ReplaceLocTable(LocalizationData.LocTable locTable, Dictionary&lt;string,string&gt; replacement)
        /// runs after SetLocalizationTable / SetFallbackLocalizationTable fills the table. We overlay translations into the table itself,
        /// so every caller (TryGetString, LocText, TMP localization) sees Chinese without per-call hooks.
        /// </summary>
        public static void ReplaceLocTablePostfix(LocalizationManager __instance, LocalizationData.LocTable locTable)
        {
            var state = LocalizationState.Current;
            if (state == null || __instance == null)
            {
                return;
            }

            state.OnLocTableReplaced(__instance.GetCurrentLanguage(), locTable);
        }

        /// <summary>
        /// StartupLocalization.GetString(string locID, string localePassed = "") is backed by a built-in ScriptableObject
        /// (resources.assets) used before the gzip table is loaded (language select / loading screen / login prompt).
        /// </summary>
        public static void StartupGetStringPostfix(StartupLocalization __instance, string locID, string localePassed, ref string __result)
        {
            var state = LocalizationState.Current;
            if (state == null || __instance == null)
            {
                return;
            }

            try
            {
                if (!GameLanguage.IsEnglish(localePassed))
                {
                    return;
                }

                if (!__instance.DisplayLocIDs && state.TryTranslateStartupText(locID, __result, out var translated))
                {
                    __result = translated;
                }
            }
            catch (Exception ex)
            {
                state.Log.LogError("[zh-CN] StartupLocalization.GetString postfix failed: " + ex.GetType().FullName + ": " + ex.Message);
            }
        }

        /// <summary>
        /// LanguageSelect.Initialize: the first-run language button text "English" is a literal baked into the prefab
        /// (no LocText component), so it is replaced directly when the Chinese font is available.
        /// </summary>
        public static void LanguageSelectPostfix(LanguageSelect __instance)
        {
            var state = LocalizationState.Current;
            if (state == null || __instance == null || !state.AllowsTextLocalization)
            {
                return;
            }

            try
            {
                if (!GameLanguage.IsEnglish(null))
                {
                    return;
                }

                foreach (var text in __instance.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (text != null && text.text == SpecialTexts.EnglishButtonText)
                    {
                        text.text = SpecialTexts.SimplifiedChineseName;
                    }
                }
            }
            catch (Exception ex)
            {
                state.Log.LogError("[zh-CN] LanguageSelect.Initialize postfix failed: " + ex.GetType().FullName + ": " + ex.Message);
            }
        }
    }
}

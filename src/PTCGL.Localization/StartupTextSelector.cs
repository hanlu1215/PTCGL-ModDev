using System.Collections.Generic;
using PTCGL.Core;

namespace PTCGL.Localization
{
    /// <summary>
    /// Selects the translation for a StartupLocalization entry: forced text first, then
    /// ui.json when it has the loc ID (falling back to the built-in startup translations
    /// only when ui.json lacks the key), keeping English when format tokens differ.
    /// Mirrors Quaxly.Localization Text/StartupTextSelector.cs (Apache-2.0).
    /// </summary>
    public static class StartupTextSelector
    {
        public static bool TryTranslate(
            string locId,
            string original,
            UiTranslations ui,
            IReadOnlyDictionary<string, string> builtIn,
            IReadOnlyDictionary<string, string> forced,
            out string result)
        {
            if (!string.IsNullOrEmpty(locId) && forced.TryGetValue(locId.ToLowerInvariant(), out var fromForced))
            {
                result = fromForced;
                return true;
            }

            if (ui != null && ui.TryGet(locId, out var fromUi))
            {
                return LocTableOverlay.TryTranslate(original, fromUi, out result);
            }

            if (!string.IsNullOrEmpty(locId) && builtIn.TryGetValue(locId, out var fromBuiltIn))
            {
                return LocTableOverlay.TryTranslate(original, fromBuiltIn, out result);
            }

            result = original;
            return false;
        }
    }
}

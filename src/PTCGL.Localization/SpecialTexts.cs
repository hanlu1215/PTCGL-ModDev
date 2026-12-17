using System;
using System.Collections.Generic;

namespace PTCGL.Localization
{
    /// <summary>
    /// Loc IDs handled specially without going through the translation files
    /// (see Quaxly.Localization docs/special-texts.md, Apache-2.0).
    /// </summary>
    public static class SpecialTexts
    {
        public const string SimplifiedChineseName = "简体中文";
        public const string EnglishButtonText = "English";
        public const string EnglishNameLocId = "settings_en";
        public const string EnglishNameLowerLocId = "settings_en_lower";

        /// <summary>Forced texts, keyed by lowercase loc ID; take precedence over ui.json/built-in startup texts.</summary>
        public static IReadOnlyDictionary<string, string> ForcedTexts { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [EnglishNameLocId] = SimplifiedChineseName,
            [EnglishNameLowerLocId] = SimplifiedChineseName,
        };
    }
}

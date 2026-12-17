using System;
using System.Collections.Generic;
using System.Linq;

namespace PTCGL.Localization.Fonts
{
    /// <summary>
    /// Font availability gate: the game's built-in TMP fonts contain no CJK glyphs, so
    /// translations are applied only after a usable Chinese font bundle has been loaded.
    /// Ported from Quaxly.Localization Fonts/FontAvailability.cs (Apache-2.0).
    /// </summary>
    public sealed class FontAvailability
    {
        public const string RegularAssetName = "Regular";
        public const string MediumAssetName = "Medium";
        public const string BoldAssetName = "Bold";

        public static IReadOnlyList<string> RequiredAssetNames { get; } = new[] { RegularAssetName, MediumAssetName, BoldAssetName };

        private FontAvailability(bool allowsTextLocalization, string reason)
        {
            AllowsTextLocalization = allowsTextLocalization;
            Reason = reason;
        }

        public bool AllowsTextLocalization { get; }
        public string Reason { get; }

        public static FontAvailability Unavailable(string reason) => new FontAvailability(false, reason);

        public static FontAvailability FromLoadedAssets(ICollection<string> loadedAssetNames)
        {
            var missing = RequiredAssetNames.Where(name => !loadedAssetNames.Contains(name)).ToArray();
            return missing.Length == 0
                ? new FontAvailability(true, string.Empty)
                : new FontAvailability(false, "font bundle lacks " + string.Join(", ", missing));
        }
    }
}

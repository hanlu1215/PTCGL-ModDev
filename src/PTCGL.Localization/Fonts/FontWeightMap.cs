using System;
using System.Collections.Generic;

namespace PTCGL.Localization.Fonts
{
    /// <summary>
    /// Maps the game's Akko TMP font assets to the matching weight in the Chinese font
    /// bundle (Medium/Bold/Regular). Fonts not listed (non-Akko) receive the Medium font
    /// through TMP_Settings.fallbackFontAssets.
    /// Ported from Quaxly.Localization Fonts/FontWeightMap.cs (Apache-2.0).
    /// </summary>
    public static class FontWeightMap
    {
        private const string Regular = FontAvailability.RegularAssetName;
        private const string Medium = FontAvailability.MediumAssetName;
        private const string Bold = FontAvailability.BoldAssetName;

        private static readonly Dictionary<string, string> AssetNames = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Text_Medium"] = Medium,
            ["Text_MediumItalic"] = Medium,
            ["Text_MediumItalicBlk"] = Medium,
            ["Display_Md"] = Medium,
            ["Display_MdIt"] = Medium,
            ["Text_Bold"] = Bold,
            ["Text_BoldItalic"] = Bold,
            ["Text_BoldOutline"] = Bold,
            ["Display_Bd"] = Bold,
            ["Display_BdIt"] = Bold,
            ["Display_BdOutline"] = Bold,
            ["Text_Black"] = Bold,
            ["Text_BlackItalic"] = Bold,
            ["Display_Blk"] = Bold,
            ["Display_BlkIt"] = Bold,
            ["Text_Regular"] = Regular,
            ["Text_Italic"] = Regular,
            ["Display_Rg"] = Regular,
            ["Display_It"] = Regular,
            ["Text_Light"] = Regular,
            ["Text_LightItalic"] = Regular,
            ["Display_Lt"] = Regular,
            ["Display_LtIt"] = Regular,
            ["Text_Thin"] = Regular,
            ["Text_ThinItalic"] = Regular,
            ["Display_Th"] = Regular,
            ["Display_ThIt"] = Regular,
        };

        public static bool TryGetAssetName(string fontAssetName, out string assetName)
        {
            if (string.IsNullOrEmpty(fontAssetName))
            {
                assetName = null;
                return false;
            }

            return AssetNames.TryGetValue(fontAssetName, out assetName);
        }
    }
}

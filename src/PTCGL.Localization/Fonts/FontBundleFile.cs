using System;
using System.IO;
using PTCGL.Core;

namespace PTCGL.Localization.Fonts
{
    /// <summary>
    /// Locates the Chinese TMP font bundle. Default location:
    /// &lt;plugin&gt;/translations/zh-CN/fonts/quaxly-localization-fonts.bundle.
    /// Optional absolute-path override via the PTCGL_ZH_CN_FONT_BUNDLE environment variable.
    /// </summary>
    public static class FontBundleFile
    {
        public const string OverrideEnvironmentVariable = "PTCGL_ZH_CN_FONT_BUNDLE";

        public static string Resolve(ModPaths paths, out string error)
        {
            error = null;
            var overrideValue = Environment.GetEnvironmentVariable(OverrideEnvironmentVariable);
            if (!string.IsNullOrWhiteSpace(overrideValue))
            {
                var trimmed = overrideValue.Trim();
                try
                {
                    if (!Path.IsPathFullyQualified(trimmed))
                    {
                        error = "font bundle override must be an absolute local file path";
                        return null;
                    }

                    return Path.GetFullPath(trimmed);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
                {
                    error = "font bundle override path is invalid";
                    return null;
                }
            }

            return paths.FontBundleFile;
        }
    }
}

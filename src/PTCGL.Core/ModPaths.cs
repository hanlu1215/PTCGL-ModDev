using System;
using System.IO;

namespace PTCGL.Core
{
    /// <summary>
    /// All writable and read-only locations used by the mod. Everything lives inside the
    /// mod's own plugin directory; the game's original files are never touched.
    /// </summary>
    public sealed class ModPaths
    {
        public string PluginDir { get; }
        public string TranslationsRoot { get; }
        public string LocaleDir { get; }
        public string LocaleId { get; }
        public string UntranslatedDir { get; }
        public string CardsCacheDir => Path.Combine(PluginDir, "cards-cache");
        public string DisabledMarker => Path.Combine(PluginDir, "disabled");

        public ModPaths(string pluginDir, string localeId = "zh-CN")
        {
            if (string.IsNullOrEmpty(pluginDir))
            {
                throw new ArgumentException("Plugin directory must not be empty.", nameof(pluginDir));
            }

            PluginDir = pluginDir;
            LocaleId = localeId;
            TranslationsRoot = Path.Combine(pluginDir, "translations");
            LocaleDir = Path.Combine(TranslationsRoot, localeId);
            UntranslatedDir = Path.Combine(pluginDir, "untranslated");
        }

        public string UiFile => Path.Combine(LocaleDir, "ui.json");
        public string CardsFile => Path.Combine(LocaleDir, "cards.json");
        public string DictionaryFile => Path.Combine(LocaleDir, "dictionary.json");
        public string ManifestFile => Path.Combine(LocaleDir, "manifest.json");
        public string FontsDir => Path.Combine(LocaleDir, "fonts");
        public string FontBundleFile => Path.Combine(FontsDir, "quaxly-localization-fonts.bundle");
        public string UntranslatedUiFile => Path.Combine(UntranslatedDir, "ui_untranslated.json");
        public string TokenMismatchUiFile => Path.Combine(UntranslatedDir, "ui_token_mismatch.json");

        public bool IsDisabled => File.Exists(DisabledMarker);
    }
}

using System;
using System.IO;
using Newtonsoft.Json;

namespace PTCGL.Core
{
    /// <summary>
    /// Immutable view over the zh-CN translation resources loaded from disk
    /// (translations/zh-CN/ui.json + cards.json + manifest.json). Any missing key simply
    /// falls back to the game's original English text.
    /// </summary>
    public sealed class TranslationStore
    {
        private TranslationStore(ModPaths paths, UiTranslations ui, CardTranslations cards, TranslationManifest manifest)
        {
            Paths = paths;
            Ui = ui;
            Cards = cards;
            Manifest = manifest;
        }

        public ModPaths Paths { get; }
        public UiTranslations Ui { get; }
        public CardTranslations Cards { get; }
        public TranslationManifest Manifest { get; }

        public int UiKeyCount => Ui.Count;
        public int CardCount => Cards.Count;
        public string TranslationVersion => Manifest?.GeneratedAt ?? "unknown";

        public static TranslationStore Empty(ModPaths paths)
        {
            return new TranslationStore(paths, UiTranslations.Empty, CardTranslations.Empty, null);
        }

        /// <summary>
        /// Loads ui.json and cards.json. Missing optional files are tolerated (English
        /// fallback mode); malformed files throw and are reported by the caller.
        /// </summary>
        public static TranslationStore Load(ModPaths paths)
        {
            var ui = UiTranslations.Empty;
            var cards = CardTranslations.Empty;
            TranslationManifest manifest = null;

            if (File.Exists(paths.UiFile))
            {
                ui = UiTranslations.Parse(File.ReadAllBytes(paths.UiFile));
            }

            if (File.Exists(paths.CardsFile))
            {
                cards = CardTranslations.Parse(File.ReadAllBytes(paths.CardsFile), CardFieldMap.TranslationKeys);
            }

            if (File.Exists(paths.ManifestFile))
            {
                manifest = JsonConvert.DeserializeObject<TranslationManifest>(File.ReadAllText(paths.ManifestFile));
            }

            return new TranslationStore(paths, ui, cards, manifest);
        }
    }
}

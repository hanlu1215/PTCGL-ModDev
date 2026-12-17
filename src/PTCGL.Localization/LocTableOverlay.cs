using System;
using System.Collections.Generic;
using PTCGL.Core;

namespace PTCGL.Localization
{
    public struct OverlayCounts
    {
        public int Applied;
        public int TokenMismatches;
        public int NotInTable;
    }

    /// <summary>
    /// Overlays translations into a game localization table (LocalizationData.LocTable):
    /// only existing keys are replaced (via AddOrReplace - the indexer setter throws on
    /// existing keys), entries whose format tokens differ from the English original are
    /// kept in English, and keys present in the table but untranslated are reported.
    /// Mirrors Quaxly.Localization Text/LocTableOverlay.cs (Apache-2.0).
    /// </summary>
    public static class LocTableOverlay
    {
        public static OverlayCounts Apply(
            IDictionary<string, string> table,
            Action<string, string> addOrReplace,
            UiTranslations translations,
            IReadOnlyDictionary<string, string> forced,
            Action<string, string> onUntranslated,
            Action<string, string> onTokenMismatch)
        {
            var counts = new OverlayCounts();
            if (table == null)
            {
                return counts;
            }

            var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Snapshot keys first: AddOrReplace mutates the dictionary we are enumerating.
            var keys = new List<string>(table.Keys);
            foreach (var key in keys)
            {
                var normalized = key.ToLowerInvariant();
                if (forced.TryGetValue(normalized, out var forcedText))
                {
                    addOrReplace(key, forcedText);
                    handled.Add(normalized);
                    counts.Applied++;
                    continue;
                }

                if (translations != null && translations.TryGet(normalized, out var translated))
                {
                    handled.Add(normalized);
                    var original = table[key];
                    if (TryTranslate(original, translated, out var result))
                    {
                        addOrReplace(key, result);
                        counts.Applied++;
                    }
                    else
                    {
                        counts.TokenMismatches++;
                        onTokenMismatch?.Invoke(key, original);
                    }
                    continue;
                }

                // No translation: keep the English original and report it for the exporter.
                onUntranslated?.Invoke(key, table[key]);
            }

            // Report translation entries whose key does not exist in the loaded game table
            // (stale keys from older game versions / new keys not yet in this table).
            if (translations != null)
            {
                foreach (var key in translations.Entries.Keys)
                {
                    if (!handled.Contains(key) && !table.ContainsKey(key))
                    {
                        counts.NotInTable++;
                    }
                }
            }

            return counts;
        }

        public static bool TryTranslate(string original, string translated, out string result)
        {
            if (TextTokens.HaveSameTokens(original, translated))
            {
                result = translated;
                return true;
            }

            result = original;
            return false;
        }
    }
}

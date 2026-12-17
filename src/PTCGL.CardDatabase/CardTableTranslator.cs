using System;
using System.Collections.Generic;
using System.Data;
using PTCGL.Core;

namespace PTCGL.CardDatabase
{
    public struct CardTableCounts
    {
        public int RowsTranslated;
        public int FieldsWritten;
        public int TokenMismatches;
        public int ProtectedSkipped;
    }

    /// <summary>
    /// Rewrites a freshly deserialized card DataTable in place using translations keyed by
    /// the stable <c>archetypeID</c> column. Fields whose English original is empty or a
    /// protected sentinel (e.g. "union_function") are not written; a field is skipped when
    /// its format tokens (and, for attack names, bracket groups) do not match the English
    /// original. Only EN tables are touched and <c>EN Card Name</c> itself is never modified.
    ///
    /// Ported from Quaxly.Localization Cards/CardTableTranslator.cs (Apache-2.0).
    /// </summary>
    public static class CardTableTranslator
    {
        public static bool IsEnglishTable(string tableName)
        {
            if (string.IsNullOrEmpty(tableName))
            {
                return false;
            }

            var separator = tableName.LastIndexOf('_');
            return separator >= 0
                && string.Equals(tableName.Substring(separator + 1), "EN", StringComparison.OrdinalIgnoreCase);
        }

        public static CardTableCounts Apply(
            DataTable table,
            string archetypeColumn,
            IReadOnlyList<CardFieldRule> rules,
            IReadOnlyCollection<string> protectedValues,
            CardTranslations translations)
        {
            var counts = new CardTableCounts();
            if (table == null || translations == null || !table.Columns.Contains(archetypeColumn))
            {
                return counts;
            }

            var archetype = table.Columns[archetypeColumn];
            var usable = new List<ResolvedRule>();
            foreach (var rule in rules)
            {
                DataColumn source = null;
                DataColumn target = null;
                if (table.Columns.Contains(rule.SourceColumn)) source = table.Columns[rule.SourceColumn];
                if (table.Columns.Contains(rule.TargetColumn)) target = table.Columns[rule.TargetColumn];
                if (source != null && target != null)
                {
                    usable.Add(new ResolvedRule(rule, source, target));
                }
            }

            var pending = new List<KeyValuePair<DataColumn, string>>();
            foreach (DataRow row in table.Rows)
            {
                var rawId = row[archetype];
                if (!(rawId is int archetypeId) || !translations.TryGet(archetypeId, out var fields))
                {
                    continue;
                }

                pending.Clear();
                foreach (var entry in usable)
                {
                    if (!fields.TryGetValue(entry.Rule.SourceColumn, out var translated)
                        || !(row[entry.Source] is string original) || original.Length == 0)
                    {
                        continue;
                    }

                    if (protectedValues != null && ContainsProtected(protectedValues, original))
                    {
                        counts.ProtectedSkipped++;
                        continue;
                    }

                    if (!PassesCheck(entry.Rule.Check, original, translated))
                    {
                        counts.TokenMismatches++;
                        continue;
                    }

                    pending.Add(new KeyValuePair<DataColumn, string>(entry.Target, translated));
                }

                foreach (var kv in pending)
                {
                    row[kv.Key] = kv.Value;
                }

                if (pending.Count > 0)
                {
                    counts.RowsTranslated++;
                    counts.FieldsWritten += pending.Count;
                }
            }

            return counts;
        }

        private static bool ContainsProtected(IReadOnlyCollection<string> protectedValues, string value)
        {
            foreach (var v in protectedValues)
            {
                if (string.Equals(v, value, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool PassesCheck(CardTokenCheck check, string original, string translated)
        {
            switch (check)
            {
                case CardTokenCheck.None:
                    return true;
                case CardTokenCheck.TokensAndBracketGroups:
                    return TextTokens.HaveSameTokens(original, translated, false)
                        && TextTokens.CountBracketGroups(original) == TextTokens.CountBracketGroups(translated);
                default:
                    return TextTokens.HaveSameTokens(original, translated, false);
            }
        }

        private sealed class ResolvedRule
        {
            public ResolvedRule(CardFieldRule rule, DataColumn source, DataColumn target)
            {
                Rule = rule;
                Source = source;
                Target = target;
            }

            public CardFieldRule Rule { get; }
            public DataColumn Source { get; }
            public DataColumn Target { get; }
        }
    }
}

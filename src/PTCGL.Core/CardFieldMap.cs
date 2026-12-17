using System.Collections.Generic;

namespace PTCGL.Core
{
    public enum CardTokenCheck
    {
        None,
        Tokens,
        TokensAndBracketGroups,
    }

    public sealed class CardFieldRule
    {
        public CardFieldRule(string sourceColumn, string targetColumn, CardTokenCheck check)
        {
            SourceColumn = sourceColumn;
            TargetColumn = targetColumn;
            Check = check;
        }

        public string SourceColumn { get; }
        public string TargetColumn { get; }
        public CardTokenCheck Check { get; }
    }

    /// <summary>
    /// Maps card translation fields to in-memory card DataTable columns. Column names are
    /// the literal strings serialized in the card database tables (<c>EN ...</c> columns),
    /// matching CardDatabase.DataAccess.CardColumnNames.
    ///
    /// Layout rationale follows Quaxly.Localization docs/card-fields.md (Apache-2.0):
    /// only <c>LocalizedCardName</c> is written for names; <c>EN Card Name</c> stays English
    /// because deck-legality and basic-energy checks compare it. Attack names/texts are
    /// rewritten in place in the EN columns that the game reads for the EN card database.
    /// </summary>
    public static class CardFieldMap
    {
        public const string ArchetypeColumn = "archetypeID";
        public const string EnglishCardNameColumn = "EN Card Name";
        public const string LocalizedCardNameColumn = "LocalizedCardName";
        public const string AdditionalSearchTextColumn = "extraSearchText";
        public const string EvolvesIntoColumn = "evolvesInto";
        public const string VUnionFormationActionName = "union_function";

        public static IReadOnlyList<CardFieldRule> Rules { get; } = BuildRules();

        public static IReadOnlyCollection<string> ProtectedValues { get; } = new[] { VUnionFormationActionName };

        public static IReadOnlyList<string> TranslationKeys { get; } = BuildKeys();

        public static string ActionNameColumn(int index) => "EN Attack Name" + Suffix(index);
        public static string ActionTextColumn(int index) => "EN Attack Text" + Suffix(index);

        private static string Suffix(int index) => index == 0 ? string.Empty : " " + (index + 1);

        private static List<CardFieldRule> BuildRules()
        {
            var rules = new List<CardFieldRule>
            {
                new CardFieldRule(EnglishCardNameColumn, LocalizedCardNameColumn, CardTokenCheck.Tokens),
            };
            for (var i = 0; i < 4; i++)
            {
                var col = ActionNameColumn(i);
                rules.Add(new CardFieldRule(col, col, CardTokenCheck.TokensAndBracketGroups));
            }
            for (var i = 0; i < 4; i++)
            {
                var col = ActionTextColumn(i);
                rules.Add(new CardFieldRule(col, col, CardTokenCheck.Tokens));
            }
            rules.Add(new CardFieldRule(AdditionalSearchTextColumn, AdditionalSearchTextColumn, CardTokenCheck.None));
            rules.Add(new CardFieldRule(EvolvesIntoColumn, EvolvesIntoColumn, CardTokenCheck.None));
            return rules;
        }

        private static List<string> BuildKeys()
        {
            var keys = new List<string>();
            foreach (var rule in Rules)
            {
                if (!keys.Contains(rule.SourceColumn))
                {
                    keys.Add(rule.SourceColumn);
                }
            }
            return keys;
        }
    }
}

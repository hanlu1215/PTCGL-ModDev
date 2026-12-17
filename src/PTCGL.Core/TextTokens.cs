using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PTCGL.Core
{
    /// <summary>
    /// Format tokens that a translation must preserve verbatim: <c>{...}</c> placeholders
    /// and energy/card markers, non-layout angle-bracket tags (<c>&lt;sprite ...&gt;</c>,
    /// <c>&lt;link ...&gt;</c>, literal <c>&lt;date&gt;</c>, ...) and UI <c>[...]</c>
    /// runtime placeholders.
    ///
    /// Adapted from Quaxly.Localization (Apache-2.0), Text/TextTokens.cs.
    /// </summary>
    public static class TextTokens
    {
        private static readonly Regex BracePattern = new Regex(@"\{\{|\}\}|\{[^{}]*\}|[{}]", RegexOptions.CultureInvariant);
        private static readonly Regex TagPattern = new Regex(@"</?(?<name>[A-Za-z][^\s=>""]*)[^>]*>", RegexOptions.CultureInvariant);
        private static readonly Regex BracketPattern = new Regex(@"\[[^\[\]]*\]", RegexOptions.CultureInvariant);

        private static readonly HashSet<string> LayoutTagNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "b", "i", "u", "s", "br", "color", "size", "align", "nobr", "indent", "sup", "sub", "mark", "alpha",
            "cspace", "line-height", "line-indent", "margin", "voffset", "lowercase", "uppercase", "smallcaps",
            "allcaps", "font-weight", "pos", "space", "width", "rotate", "noparse", "strikethrough", "underline",
            "span", "p", "strong", "em",
        };

        public static List<string> Extract(string text, bool includeBracketPlaceholders = true)
        {
            var tokens = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                return tokens;
            }

            // Braces may appear inside tag attributes; string.Format runs on the whole text
            // before TMP parses tags, so collect both kinds in source order.
            var matches = BracePattern.Matches(text).Cast<Match>()
                .Concat(TagPattern.Matches(text).Cast<Match>())
                .OrderBy(m => m.Index);
            foreach (var match in matches)
            {
                var name = match.Groups["name"];
                if (!name.Success || !LayoutTagNames.Contains(name.Value))
                {
                    tokens.Add(match.Value);
                }
            }

            if (includeBracketPlaceholders)
            {
                tokens.AddRange(BracketPattern.Matches(text).Cast<Match>().Select(m => m.Value));
            }

            return tokens;
        }

        /// <summary>True when both texts carry the same multiset of required tokens (order may differ).</summary>
        public static bool HaveSameTokens(string original, string translated, bool includeBracketPlaceholders = true)
        {
            var left = Extract(original, includeBracketPlaceholders);
            var right = Extract(translated, includeBracketPlaceholders);
            if (left.Any(t => t == "{" || t == "}") || right.Any(t => t == "{" || t == "}"))
            {
                return false;
            }

            left.Sort(StringComparer.Ordinal);
            right.Sort(StringComparer.Ordinal);
            return left.SequenceEqual(right, StringComparer.Ordinal);
        }

        public static int CountBracketGroups(string text)
        {
            return string.IsNullOrEmpty(text) ? 0 : BracketPattern.Matches(text).Count;
        }
    }
}

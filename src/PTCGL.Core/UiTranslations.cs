using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace PTCGL.Core
{
    /// <summary>
    /// UI translation dictionary: lowercase locId -> Chinese text.
    /// The game lowercases resource IDs before table lookup, so keys are normalized to
    /// lower-case at load time (mirrors Quaxly.Localization's UiTranslations, Apache-2.0).
    /// </summary>
    public sealed class UiTranslations
    {
        private readonly Dictionary<string, string> _entries;

        private UiTranslations(Dictionary<string, string> entries, int ignoredEntries)
        {
            _entries = entries;
            IgnoredEntries = ignoredEntries;
        }

        public IReadOnlyDictionary<string, string> Entries => _entries;
        public int Count => _entries.Count;
        public int IgnoredEntries { get; }

        public static UiTranslations Empty { get; } = new UiTranslations(new Dictionary<string, string>(StringComparer.Ordinal), 0);

        public bool TryGet(string locId, out string translation)
        {
            translation = string.Empty;
            if (string.IsNullOrEmpty(locId))
            {
                return false;
            }

            return _entries.TryGetValue(locId.ToLowerInvariant(), out translation);
        }

        public static UiTranslations Parse(byte[] utf8Json)
        {
            var entries = new Dictionary<string, string>(StringComparer.Ordinal);
            var ignored = 0;
            try
            {
                var text = DecodeUtf8(utf8Json);
                using (var reader = new JsonTextReader(new StringReader(text)))
                {
                    if (!reader.Read() || reader.TokenType != JsonToken.StartObject)
                    {
                        throw new InvalidDataException("ui.json is not a JSON object");
                    }

                    while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
                    {
                        var key = ((reader.Value as string) ?? string.Empty).ToLowerInvariant();
                        reader.Read();
                        if (reader.TokenType == JsonToken.String && reader.Value is string s && s.Length > 0 && key.Length > 0)
                        {
                            entries[key] = s;
                        }
                        else
                        {
                            reader.Skip();
                            ignored++;
                        }
                    }

                    if (reader.Read())
                    {
                        throw new InvalidDataException("ui.json has trailing content");
                    }
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("ui.json is not valid JSON: " + ex.Message, ex);
            }

            return new UiTranslations(entries, ignored);
        }

        internal static string DecodeUtf8(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return string.Empty;
            }

            var offset = 0;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                offset = 3;
            }

            return Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset);
        }
    }
}

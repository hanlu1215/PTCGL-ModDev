using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Newtonsoft.Json;

namespace PTCGL.Core
{
    /// <summary>
    /// Card translation content: flat JSON keyed by the game's stable <c>archetypeID</c>
    /// (decimal integer), each value an object of "source column name -> Chinese text".
    /// Matches the column-oriented layout used by Quaxly.Localization's cards content.
    /// </summary>
    public sealed class CardTranslations
    {
        private static readonly IReadOnlyDictionary<string, string> EmptyFields = new Dictionary<string, string>(StringComparer.Ordinal);

        private readonly Dictionary<int, IReadOnlyDictionary<string, string>> _cards;

        private CardTranslations(Dictionary<int, IReadOnlyDictionary<string, string>> cards, int ignoredKeys)
        {
            _cards = cards;
            IgnoredKeys = ignoredKeys;
        }

        public static CardTranslations Empty { get; } =
            new CardTranslations(new Dictionary<int, IReadOnlyDictionary<string, string>>(), 0);

        public int Count => _cards.Count;
        public int IgnoredKeys { get; }

        public bool TryGet(int archetypeId, out IReadOnlyDictionary<string, string> fields)
        {
            if (_cards.TryGetValue(archetypeId, out var value))
            {
                fields = value;
                return true;
            }

            fields = EmptyFields;
            return false;
        }

        public static CardTranslations Parse(byte[] utf8Json, IEnumerable<string> fieldNames)
        {
            var wanted = new HashSet<string>(fieldNames, StringComparer.Ordinal);
            var cards = new Dictionary<int, IReadOnlyDictionary<string, string>>();
            var ignored = 0;
            try
            {
                var text = UiTranslations.DecodeUtf8(utf8Json);
                using (var reader = new JsonTextReader(new StringReader(text)))
                {
                    if (!reader.Read() || reader.TokenType != JsonToken.StartObject)
                    {
                        throw new InvalidDataException("cards.json is not a JSON object");
                    }

                    while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
                    {
                        var key = reader.Value as string;
                        reader.Read();
                        if (reader.TokenType != JsonToken.StartObject
                            || !int.TryParse(key, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var archetypeId))
                        {
                            reader.Skip();
                            ignored++;
                            continue;
                        }

                        var fields = ReadFields(reader, wanted);
                        if (fields.Count > 0)
                        {
                            cards[archetypeId] = fields;
                        }
                    }

                    if (reader.Read())
                    {
                        throw new InvalidDataException("cards.json has trailing content");
                    }
                }
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("cards.json is not valid JSON: " + ex.Message, ex);
            }

            return new CardTranslations(cards, ignored);
        }

        private static Dictionary<string, string> ReadFields(JsonTextReader reader, HashSet<string> wanted)
        {
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            while (reader.Read() && reader.TokenType == JsonToken.PropertyName)
            {
                var name = (reader.Value as string) ?? string.Empty;
                reader.Read();
                if (reader.TokenType == JsonToken.String && reader.Value is string text && text.Length > 0 && wanted.Contains(name))
                {
                    fields[name] = text;
                }
                else
                {
                    reader.Skip();
                }
            }

            if (reader.TokenType != JsonToken.EndObject)
            {
                throw new InvalidDataException("cards.json field object was not closed");
            }

            return fields;
        }
    }
}

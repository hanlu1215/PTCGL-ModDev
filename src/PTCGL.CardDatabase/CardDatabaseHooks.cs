using System;
using System.Data;
using System.Reflection;
using System.Threading;
using BepInEx.Logging;
using CardDatabase.DataAccess;
using HarmonyLib;
using PTCGL.Core;

namespace PTCGL.CardDatabase
{
    /// <summary>
    /// Localizes the in-memory card database tables as they are deserialized from the
    /// game's config cache. Patch point follows Quaxly.Localization Patches/CardDatabasePatch.cs
    /// (Apache-2.0): postfix on BytesCardDataTableProvider.GetCardDataTable, which runs on a
    /// thread-pool thread while the table is not yet published to any other thread.
    /// The cached JSON/DataTable files on disk are never modified.
    /// </summary>
    public static class CardDatabaseHooks
    {
        private static TranslationStore _store;
        private static ManualLogSource _log;
        private static Func<bool> _canLocalize;

        private static int _tablesSeen;
        private static int _tablesLocalized;
        private static int _rowsTranslated;
        private static int _fieldsWritten;
        private static int _tokenMismatches;
        private static int _protectedSkipped;
        private static int _errors;

        public static void Apply(Harmony harmony, TranslationStore store, ManualLogSource log, Func<bool> canLocalize)
        {
            _store = store;
            _log = log;
            _canLocalize = canLocalize;

            PatchCardTableProvider(harmony);
            PatchRichTextSuffixHelpers(harmony);
        }

        private static void PatchCardTableProvider(Harmony harmony)
        {
            try
            {
                var target = AccessTools.Method(typeof(BytesCardDataTableProvider), nameof(BytesCardDataTableProvider.GetCardDataTable), Type.EmptyTypes);
                if (target == null)
                {
                    _log.LogWarning("[zh-CN] BytesCardDataTableProvider.GetCardDataTable not found; card localization skipped.");
                    return;
                }

                harmony.Patch(target, postfix: new HarmonyMethod(typeof(CardDatabaseHooks), nameof(GetCardDataTablePostfix)));
                _log.LogInfo("[zh-CN] Patched BytesCardDataTableProvider.GetCardDataTable");
            }
            catch (Exception ex)
            {
                _log.LogError("[zh-CN] Failed to patch BytesCardDataTableProvider.GetCardDataTable");
                _log.LogError(ex);
            }
        }

        /// <summary>
        /// Keeps the sprite glyph for localized names ending in "ex"/"V" (legacy translations
        /// use e.g. "喷火龙ex" without the space the English suffix rules expect).
        /// </summary>
        private static void PatchRichTextSuffixHelpers(Harmony harmony)
        {
            try
            {
                var type = typeof(CardDataRowRichTextTransformer);
                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                MethodInfo exMethod = null;
                MethodInfo vMethod = null;
                foreach (var m in type.GetMethods(flags))
                {
                    var ps = m.GetParameters();
                    if (m.Name == "ReplaceExLowerInCardNameWithSpriteTag" && ps.Length == 2 && ps[0].ParameterType == typeof(string))
                    {
                        exMethod = m;
                    }
                    else if (m.Name == "ReplaceVInCardNameWithSpriteTag" && ps.Length == 1 && ps[0].ParameterType == typeof(string))
                    {
                        vMethod = m;
                    }
                }

                if (exMethod != null)
                {
                    harmony.Patch(exMethod, prefix: new HarmonyMethod(typeof(CardDatabaseHooks), nameof(ExSuffixPrefix)));
                    _log.LogInfo("[zh-CN] Patched CardDataRowRichTextTransformer.ReplaceExLowerInCardNameWithSpriteTag");
                }

                if (vMethod != null)
                {
                    harmony.Patch(vMethod, prefix: new HarmonyMethod(typeof(CardDatabaseHooks), nameof(VSuffixPrefix)));
                    _log.LogInfo("[zh-CN] Patched CardDataRowRichTextTransformer.ReplaceVInCardNameWithSpriteTag");
                }
            }
            catch (Exception ex)
            {
                _log.LogWarning("[zh-CN] Rich-text suffix helper patching skipped: " + ex.Message);
            }
        }

        private static void ExSuffixPrefix(ref string input)
        {
            if (!string.IsNullOrEmpty(input) && input.EndsWith("ex", StringComparison.Ordinal)
                && !input.EndsWith(" ex", StringComparison.Ordinal) && !input.EndsWith("-ex", StringComparison.Ordinal))
            {
                input = input.Substring(0, input.Length - 2) + " ex";
            }
        }

        private static void VSuffixPrefix(ref string richText)
        {
            if (!string.IsNullOrEmpty(richText) && richText.EndsWith("V", StringComparison.Ordinal)
                && !richText.EndsWith(" V", StringComparison.Ordinal) && !richText.EndsWith("-V", StringComparison.Ordinal))
            {
                richText = richText.Substring(0, richText.Length - 1) + " V";
            }
        }

        public static void GetCardDataTablePostfix(CardDataTable __result)
        {
            if (__result == null || _store == null)
            {
                return;
            }

            try
            {
                var table = __result.SourceDataTable;
                if (table == null)
                {
                    return;
                }

                var seen = Interlocked.Increment(ref _tablesSeen);
                if (!_canLocalize() || !CardTableTranslator.IsEnglishTable(table.TableName))
                {
                    return;
                }

                var counts = CardTableTranslator.Apply(
                    table,
                    CardFieldMap.ArchetypeColumn,
                    CardFieldMap.Rules,
                    CardFieldMap.ProtectedValues,
                    _store.Cards);

                Interlocked.Increment(ref _tablesLocalized);
                Interlocked.Add(ref _rowsTranslated, counts.RowsTranslated);
                Interlocked.Add(ref _fieldsWritten, counts.FieldsWritten);
                Interlocked.Add(ref _tokenMismatches, counts.TokenMismatches);
                Interlocked.Add(ref _protectedSkipped, counts.ProtectedSkipped);

                // Keep logging light: a summary line per 40 localized tables.
                var localized = Volatile.Read(ref _tablesLocalized);
                if (localized % 40 == 1 || counts.TokenMismatches > 0 && localized <= 10)
                {
                    _log.LogInfo(
                        "[zh-CN] Card tables localized: tables=" + localized + "/" + seen
                        + ", rows=" + Volatile.Read(ref _rowsTranslated)
                        + ", fields=" + Volatile.Read(ref _fieldsWritten)
                        + ", tokenMismatchSkipped=" + Volatile.Read(ref _tokenMismatches)
                        + ", protectedSkipped=" + Volatile.Read(ref _protectedSkipped));
                }
            }
            catch (Exception ex)
            {
                if (Interlocked.Increment(ref _errors) <= 10)
                {
                    _log.LogError("[zh-CN] Card table localization failed: " + ex);
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;
using HarmonyLib;
using MatchLogic;
using RainierClientSDK;

namespace Ptcgl.LanBridge
{
    /// <summary>
    /// Raises the difficulty of the built-in offline "Test Deck" AI without replacing
    /// MatchLogic: better play order (draw/search trainers first, gust last), smarter
    /// starter selection (high-HP/evolution basics instead of first/random), chooses the
    /// highest-damage legal attack, and allows more actions per turn.
    /// Every patch is defensive and falls back to the original game behavior on error.
    /// </summary>
    internal static class OfflineAiTuning
    {
        private static ManualLogSource _log;
        private static FieldInfo _handField;
        private static FieldInfo _pokemonField;
        private static FieldInfo _stateField;
        private static FieldInfo _matchIdField;
        private static FieldInfo _p2IdField;
        private static FieldInfo _restrictionField;
        private static MethodInfo _attackByEntityMethod;
        private static MethodInfo _placeCardByEntityMethod;
        private static int _loggedError;

        public static void Install(Harmony harmony, ManualLogSource log)
        {
            _log = log;
            try
            {
                var type = typeof(OfflineAI);
                _handField = AccessTools.Field(type, "hand");
                _pokemonField = AccessTools.Field(type, "pokemon");
                _stateField = AccessTools.Field(type, "state");
                _matchIdField = AccessTools.Field(type, "matchID");
                _p2IdField = AccessTools.Field(type, "p2ID");
                _restrictionField = AccessTools.Field(type, "restriction");
                _attackByEntityMethod = AccessTools.Method(type, "AttackByEntity", new[] { typeof(string), typeof(string) });
                _placeCardByEntityMethod = AccessTools.Method(type, "PlaceCardByEntity", new[] { typeof(string), typeof(BoardPos) });

                var installed = 0;
                var attemptOperations = AccessTools.Method(type, "AttemptOperations");
                if (attemptOperations != null)
                {
                    harmony.Patch(attemptOperations, transpiler: new HarmonyMethod(typeof(OfflineAiTuning), nameof(AttemptOperationsTranspiler)));
                    installed++;
                }
                var prepHand = AccessTools.Method(type, "PrepHandAndTestOperation");
                if (prepHand != null)
                {
                    harmony.Patch(prepHand, postfix: new HarmonyMethod(typeof(OfflineAiTuning), nameof(PrepHandPostfix)));
                    installed++;
                }
                var attack = AccessTools.Method(type, "AttackOpponent");
                if (attack != null && _attackByEntityMethod != null)
                {
                    harmony.Patch(attack, prefix: new HarmonyMethod(typeof(OfflineAiTuning), nameof(AttackOpponentPrefix)));
                    installed++;
                }
                var placeBasic = AccessTools.Method(type, "PlaceRandomBasic");
                if (placeBasic != null && _placeCardByEntityMethod != null)
                {
                    harmony.Patch(placeBasic, prefix: new HarmonyMethod(typeof(OfflineAiTuning), nameof(PlaceBasicPrefix)));
                    installed++;
                }

                if (installed > 0)
                {
                    log.LogInfo("[lan-ai] offline AI difficulty tuning installed (" + installed + " patches): smart hand order, best attack, best starter, more actions per turn.");
                }
                else
                {
                    log.LogWarning("[lan-ai] OfflineAI methods not found; test-deck AI stays at original difficulty.");
                }
            }
            catch (Exception ex)
            {
                log.LogWarning("[lan-ai] offline AI tuning install failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static void LogErrorOnce(string message)
        {
            if (System.Threading.Interlocked.Increment(ref _loggedError) <= 3 && _log != null)
            {
                _log.LogWarning("[lan-ai] " + message);
            }
        }

        private static IEnumerable<CodeInstruction> AttemptOperationsTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            // operationMax is a private readonly field initialized inline to 10.
            // Rewrite its load in AttemptOperations to 28 instead of mutating the
            // readonly field via reflection (which some Mono runtimes reject).
            bool replaced = false;
            foreach (var instruction in instructions)
            {
                if (!replaced
                    && instruction.opcode == OpCodes.Ldfld
                    && instruction.operand is FieldInfo field
                    && field.Name == "operationMax")
                {
                    yield return new CodeInstruction(OpCodes.Ldc_I4, 28);
                    replaced = true;
                    continue;
                }
                yield return instruction;
            }
        }

        private static void PrepHandPostfix(OfflineAI __instance)
        {
            try
            {
                if (__instance == null || _handField == null) return;
                var hand = _handField.GetValue(__instance) as List<CardEntity>;
                if (hand == null || hand.Count < 2) return;
                hand.Sort(delegate(CardEntity a, CardEntity b)
                {
                    int sa = ScoreHandCard(a);
                    int sb = ScoreHandCard(b);
                    if (sa != sb) return sb.CompareTo(sa);
                    return string.CompareOrdinal(a == null ? "" : a.cardSourceID, b == null ? "" : b.cardSourceID);
                });
            }
            catch (Exception ex)
            {
                LogErrorOnce("hand-order patch failed: " + ex.Message);
            }
        }

        private static int ScoreHandCard(CardEntity card)
        {
            if (card == null) return 0;
            string name = (card.cardName ?? "").ToLowerInvariant();
            // Search / draw / energy acceleration first.
            if (name.Contains("buddy-buddy poffin")) return 100;
            if (name.Contains("ultra ball")) return 99;
            if (name.Contains("nest ball")) return 97;
            if (name.Contains("earthen vessel")) return 96;
            if (name.Contains("poké pad") || name.Contains("poke pad")) return 94;
            if (name.Contains("night stretcher")) return 90;
            if (name.Contains("prime catcher")) return 86;
            if (name.Contains("counter catcher")) return 85;
            if (name.Contains("professor's research")) return 88;
            if (name.Contains("iono")) return 87;
            if (name.Contains("arven")) return 86;
            if (name.Contains("lillie's determination")) return 84;
            if (name.Contains("carmine")) return 82;
            if (name.Contains("hilda")) return 80;
            if (name.Contains("crispin")) return 78;
            if (name.Contains("dawn")) return 77;
            if (name.Contains("team rocket's petrel")) return 76;
            if (name.Contains("judge")) return 74;
            if (name.Contains("switch") || name.Contains("escape rope")) return 72;
            if (name.Contains("energy search")) return 68;
            if (name.Contains("energy retrieval")) return 64;
            if (name.Contains("super rod")) return 62;
            if (name.Contains("lana's aid")) return 60;
            // Boss's Orders is strongest as a finisher after setting up / drawing.
            if (name.Contains("boss's orders")) return 45;

            CardFormat format = card.baseCardFormat;
            if (format == CardFormat.Pokemon)
            {
                CardStage stage = CardStage.NONE;
                try { stage = card.cardSource != null ? card.cardSource.cardStage : CardStage.NONE; } catch { }
                if (stage == CardStage.Stage2) return 58;
                if (stage == CardStage.Stage1) return 54;
                return 42;
            }
            if (format == CardFormat.TrainerSupporter) return 45;
            if (format == CardFormat.TrainerItem || format == CardFormat.TrainerItemPokemon) return 40;
            if (format == CardFormat.TrainerTool) return 38;
            if (format == CardFormat.TrainerStadium) return 36;
            if (format == CardFormat.BasicEnergy || format == CardFormat.SpecialEnergy) return 18;
            return 20;
        }

        private static bool AttackOpponentPrefix(OfflineAI __instance, ref bool __result)
        {
            try
            {
                if (__instance == null || _pokemonField == null || _stateField == null || _matchIdField == null || _p2IdField == null)
                {
                    return true;
                }
                var pokemon = _pokemonField.GetValue(__instance) as List<CardEntity>;
                var state = _stateField.GetValue(__instance) as StateInformation;
                var matchID = _matchIdField.GetValue(__instance) as string;
                var p2ID = _p2IdField.GetValue(__instance) as string;
                if (pokemon == null || state == null || string.IsNullOrEmpty(matchID) || string.IsNullOrEmpty(p2ID))
                {
                    return true;
                }

                CardEntity bestCard = null;
                string bestGuid = null;
                int bestScore = int.MinValue;
                foreach (var card in pokemon)
                {
                    if (card == null) continue;
                    List<MatchAction> actions;
                    try { actions = card.GetUseActions(state); } catch { continue; }
                    if (actions == null) continue;
                    foreach (var action in actions)
                    {
                        if (action == null || action.actionType != ActionType.Attack) continue;
                        bool canUse;
                        try
                        {
                            canUse = MatchUserOperations.CanUseCard(card.entityID, action.actionGuid, matchID, p2ID, 2,
                                MatchUserOperations.CanPerformRestriction.CheckLoss);
                        }
                        catch { continue; }
                        if (!canUse) continue;
                        int score = ScoreAttack(card, action, state);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestCard = card;
                            bestGuid = action.actionGuid;
                        }
                    }
                }
                if (bestCard == null || string.IsNullOrEmpty(bestGuid)) return true;
                _attackByEntityMethod.Invoke(__instance, new object[] { bestCard.entityID, bestGuid });
                __result = true;
                return false;
            }
            catch (Exception ex)
            {
                LogErrorOnce("attack choice patch failed: " + ex.Message);
                return true;
            }
        }

        private static int ScoreAttack(CardEntity attacker, MatchAction action, StateInformation state)
        {
            int damage = 0;
            bool hasDamage = false;
            int damageParts = 0;
            CardAction cardAction = action as CardAction;
            if (cardAction != null && cardAction.subActions != null)
            {
                foreach (var sub in cardAction.subActions)
                {
                    var applyDamage = sub as ApplyDamage;
                    if (applyDamage == null) continue;
                    damageParts++;
                    int value = 0;
                    try
                    {
                        if (applyDamage.damageValue != null)
                        {
                            value = applyDamage.damageValue.GetValue(attacker, state);
                        }
                    }
                    catch { }
                    if (value <= 0) value = applyDamage.maxDamage;
                    if (value > 0)
                    {
                        damage += value;
                        hasDamage = true;
                    }
                }
            }
            int score = hasDamage ? damage * 100 : (damageParts > 0 ? 25 : 5);
            int cost = 0;
            if (cardAction != null && !string.IsNullOrEmpty(cardAction.energyCost))
            {
                foreach (char ch in cardAction.energyCost)
                {
                    if (ch == '{') cost++;
                }
            }
            score -= cost;
            return score;
        }

        private static bool PlaceBasicPrefix(OfflineAI __instance, BoardPos toPos, StateInformation stateInformation, ref bool __result)
        {
            try
            {
                if (__instance == null || _handField == null || _matchIdField == null || _p2IdField == null || _placeCardByEntityMethod == null)
                {
                    return true;
                }
                var hand = _handField.GetValue(__instance) as List<CardEntity>;
                var matchID = _matchIdField.GetValue(__instance) as string;
                var p2ID = _p2IdField.GetValue(__instance) as string;
                var state = stateInformation ?? (_stateField == null ? null : _stateField.GetValue(__instance) as StateInformation);
                if (hand == null || state == null || string.IsNullOrEmpty(matchID) || string.IsNullOrEmpty(p2ID)) return true;

                var restriction = MatchUserOperations.CanPerformRestriction.CheckLossOrEndTurn;
                if (_restrictionField != null)
                {
                    try
                    {
                        var raw = _restrictionField.GetValue(__instance);
                        if (raw is MatchUserOperations.CanPerformRestriction) restriction = (MatchUserOperations.CanPerformRestriction)raw;
                    }
                    catch { }
                }

                CardEntity best = null;
                int bestScore = int.MinValue;
                foreach (var card in hand)
                {
                    if (card == null) continue;
                    CardStage stage;
                    try { stage = card.GetCardStage(state); } catch { continue; }
                    if (stage != CardStage.Basic) continue;
                    bool canPlace;
                    try { canPlace = MatchUserOperations.CanPlaceCard(card.entityID, toPos, matchID, p2ID, restriction); }
                    catch { continue; }
                    if (!canPlace) continue;

                    int score = 0;
                    try { score = card.GetTotalHP(state); } catch { try { score = card.cardSource != null ? card.cardSource.hp : 0; } catch { } }
                    try
                    {
                        if (card.evolvesInto != null && card.evolvesInto.Count > 0) score += 120;
                        if (card.cardSource != null) score -= card.cardSource.prizeValue * 15;
                    }
                    catch { }
                    // Prefer the active spot for the best attacker; otherwise fill the bench
                    // with the same high-value basics.
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = card;
                    }
                }
                if (best == null) return true;
                _placeCardByEntityMethod.Invoke(__instance, new object[] { best.entityID, toPos });
                __result = true;
                return false;
            }
            catch (Exception ex)
            {
                LogErrorOnce("starter choice patch failed: " + ex.Message);
                return true;
            }
        }
    }
}

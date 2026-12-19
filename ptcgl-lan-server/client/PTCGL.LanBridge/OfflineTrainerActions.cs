using System;
using System.Collections.Generic;
using System.Linq;
using CardDatabase.DataAccess;
using MatchLogic;

namespace Ptcgl.LanBridge
{
    /// <summary>
    /// Builds simplified CardSource useActions for common Trainer cards used by the
    /// offline Test Deck. The action / sub-action classes come from the game's MatchLogic
    /// assembly; patterns follow the CardSource data shape used by the game client.
    /// </summary>
    internal static class OfflineTrainerActions
    {
        public static List<CardAction> Build(CardDataRow row, string cardId, Action<string> logWarning = null)
        {
            var result = new List<CardAction>();
            if (row == null) return result;

            string english = (row.EnglishCardName ?? "").Trim();
            string key = Normalize(english);
            string displayName = cardId ?? english;
            string actionSourceId = "0";
            try { actionSourceId = row.GetActionID(0).ToString(); } catch { }
            try
            {
                var loc = row.LocalizedCardName;
                if (!string.IsNullOrEmpty(loc)) displayName = loc;
            }
            catch { }
            if (string.IsNullOrEmpty(displayName)) displayName = english;

            CardAction action = null;
            try
            {
                switch (key)
                {
                    case "ultra ball":
                        action = BuildUltraBall(displayName, actionSourceId);
                        break;
                    case "buddy-buddy poffin":
                        action = BuildBuddyBuddyPoffin(displayName, actionSourceId);
                        break;
                    case "poke pad":
                        action = BuildPokePad(displayName, actionSourceId);
                        break;
                    case "counter catcher":
                        action = BuildCounterCatcher(displayName, actionSourceId);
                        break;
                    case "night stretcher":
                        action = BuildNightStretcher(displayName, actionSourceId);
                        break;
                    case "boss's orders":
                    case "boss orders":
                        action = BuildBossOrders(displayName, actionSourceId);
                        break;
                    case "iono":
                        action = BuildIono(displayName, actionSourceId);
                        break;
                    case "lillie's determination":
                        action = BuildLillieDetermination(displayName, actionSourceId);
                        break;
                    case "hilda":
                        action = BuildHilda(displayName, actionSourceId);
                        break;
                }
            }
            catch (Exception ex)
            {
                action = null;
                if (logWarning != null)
                {
                    try { logWarning("trainer action build failed for '" + english + "': " + ex.Message); } catch { }
                }
            }

            if (action == null)
            {
                // Fallback: make unknown Item / Supporter cards at least playable (the
                // standard trainer flow moves the card to the discard pile; no special effect).
                action = NewTrainerAction(displayName, actionSourceId);
            }
            result.Add(action);
            return result;
        }

        private static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace('\u00e9', 'e').Replace('\u00c9', 'E');
            return s.Trim().ToLowerInvariant();
        }

        private static CardAction NewTrainerAction(string displayName, string cardId)
        {
            return new CardAction
            {
                actionGuid = Guid.NewGuid().ToString(),
                actionSourceID = cardId ?? "",
                actionName = displayName,
                actionType = ActionType.Trainer
            };
        }

        // ---------------- builders ----------------

        private static CardAction BuildUltraBall(string displayName, string cardId)
        {
            var action = NewTrainerAction(displayName, cardId);
            var handForCount = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Hand));
            handForCount.excludedOptions = new EntityGrouping
            {
                editorSettings = "SelfCard",
                entityLocations = new List<EntityLocation> { Loc(EntityCategory.Self) }
            };
            action.conditions.Add(Compare(NumberConditional.ConditionalType.GreaterThanEqual,
                Count(handForCount), Explicit(2)));
            action.conditions.Add(Exist(EntityCategory.SelfPlayer, EntityPosition.Deck));

            var discardFrom = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Hand),
                selection: Selection(2, 2));
            discardFrom.excludedOptions = new EntityGrouping
            {
                editorSettings = "SelfCard",
                entityLocations = new List<EntityLocation> { Loc(EntityCategory.Self) }
            };
            action.subActions.Add(new MoveCards
            {
                from = discardFrom,
                moveToPos = EntityPosition.Discard,
                subActionName = "Discard 2 cards from hand"
            });

            var searchFrom = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Deck),
                selection: Selection(1, 1, FormatFilter(CardFormat.Pokemon)));
            var search = new MoveCards
            {
                from = searchFrom,
                moveToPos = EntityPosition.Hand,
                revealCardToOwner = true,
                revealCardToOpponent = true,
                shuffleFromLocation = true,
                subActionName = "Search deck for a Pokemon"
            };
            search.conditions.Add(PreviousSubActionSucceeded());
            action.subActions.Add(search);
            return action;
        }

        private static CardAction BuildBuddyBuddyPoffin(string displayName, string cardId)
        {
            var action = NewTrainerAction(displayName, cardId);
            var filters = new EntityFilter[]
            {
                FormatFilter(CardFormat.Pokemon),
                StageFilter(CardStage.Basic),
                HpFilter(NumberConditional.ConditionalType.LessThanEqual, 70)
            };
            action.conditions.Add(Exist(EntityCategory.SelfPlayer, EntityPosition.Deck, filters));

            var from = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Deck),
                selection: Selection(0, 2, filters));
            action.subActions.Add(new MoveCards
            {
                from = from,
                moveToPos = EntityPosition.Bench,
                revealCardToOwner = true,
                revealCardToOpponent = true,
                shuffleFromLocation = true,
                subActionName = "Put up to 2 Basic Pokemon (70 HP or less) onto Bench"
            });
            return action;
        }

        private static CardAction BuildPokePad(string displayName, string cardId)
        {
            var action = NewTrainerAction(displayName, cardId);
            var filters = new EntityFilter[]
            {
                FormatFilter(CardFormat.Pokemon),
                NoRuleBoxFilter()
            };
            action.conditions.Add(Exist(EntityCategory.SelfPlayer, EntityPosition.Deck, filters));

            var from = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Deck),
                selection: Selection(1, 1, filters));
            action.subActions.Add(new MoveCards
            {
                from = from,
                moveToPos = EntityPosition.Hand,
                revealCardToOwner = true,
                revealCardToOpponent = true,
                shuffleFromLocation = true,
                subActionName = "Search deck for a Pokemon without a Rule Box"
            });
            return action;
        }

        private static CardAction BuildNightStretcher(string displayName, string cardId)
        {
            var action = NewTrainerAction(displayName, cardId);
            var filters = new EntityFilter[]
            {
                FormatFilter(CardFormat.Pokemon, CardFormat.BasicEnergy)
            };
            action.conditions.Add(Exist(EntityCategory.SelfPlayer, EntityPosition.Discard, filters));

            var from = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Discard),
                selection: Selection(1, 1, filters));
            action.subActions.Add(new MoveCards
            {
                from = from,
                moveToPos = EntityPosition.Hand,
                revealCardToOwner = true,
                subActionName = "Put a Pokemon or Basic Energy from discard into hand"
            });
            return action;
        }

        private static CardAction BuildBossOrders(string displayName, string cardId)
        {
            var action = NewTrainerAction(displayName, cardId);
            action.conditions.Add(Exist(EntityCategory.SelfOpponent, EntityPosition.Bench));
            action.subActions.Add(SwitchOpponentBenchToActive());
            return action;
        }

        private static CardAction BuildCounterCatcher(string displayName, string cardId)
        {
            var action = NewTrainerAction(displayName, cardId);
            action.conditions.Add(Compare(NumberConditional.ConditionalType.GreaterThan,
                Count(Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Prize))),
                Count(Group(Loc(EntityCategory.SelfOpponent, EntityPosition.Prize)))));
            action.conditions.Add(Exist(EntityCategory.SelfOpponent, EntityPosition.Bench));
            action.subActions.Add(SwitchOpponentBenchToActive());
            return action;
        }

        private static SwapCards SwitchOpponentBenchToActive()
        {
            var from = Group(Loc(EntityCategory.SelfOpponent, EntityPosition.Bench),
                selection: Selection(1, 1, selectionKey: "swap_one"));
            var to = Group(Loc(EntityCategory.SelfOpponent, EntityPosition.Active));
            return new SwapCards
            {
                from = from,
                to = to,
                editorSettings = "SwapBenchedWithActivePokemon",
                subActionName = "Switch opponent's Benched Pokemon with Active"
            };
        }

        private static CardAction BuildIono(string displayName, string cardId)
        {
            var action = NewTrainerAction(displayName, cardId);
            action.subActions.Add(new MoveCards
            {
                from = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Hand)),
                moveToPos = EntityPosition.DeckBottom,
                shuffleBeforeMove = true,
                subActionName = "Put your hand on bottom of deck"
            });
            action.subActions.Add(new MoveCards
            {
                from = Group(Loc(EntityCategory.SelfOpponent, EntityPosition.Hand)),
                moveToPos = EntityPosition.DeckBottom,
                shuffleBeforeMove = true,
                subActionName = "Put opponent's hand on bottom of deck"
            });
            action.subActions.Add(new MoveCards
            {
                from = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Deck), CountPrizes(EntityCategory.SelfPlayer)),
                moveToPos = EntityPosition.Hand,
                subActionName = "Draw cards equal to your remaining prizes"
            });
            action.subActions.Add(new MoveCards
            {
                from = Group(Loc(EntityCategory.SelfOpponent, EntityPosition.Deck), CountPrizes(EntityCategory.SelfOpponent)),
                moveToPos = EntityPosition.Hand,
                subActionName = "Opponent draws cards equal to their remaining prizes"
            });
            return action;
        }

        private static CardAction BuildLillieDetermination(string displayName, string cardId)
        {
            var action = NewTrainerAction(displayName, cardId);
            action.subActions.Add(new MoveCards
            {
                from = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Hand)),
                moveToPos = EntityPosition.Deck,
                shuffleBeforeMove = true,
                shuffleFromLocation = true,
                subActionName = "Shuffle your hand into your deck"
            });

            var draw8 = new MoveCards
            {
                from = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Deck), Explicit(8)),
                moveToPos = EntityPosition.Hand,
                subActionName = "Draw 8 cards (exactly 6 prizes remaining)"
            };
            draw8.conditions.Add(Compare(NumberConditional.ConditionalType.Equal,
                CountPrizes(EntityCategory.SelfPlayer), Explicit(6)));
            action.subActions.Add(draw8);

            var draw6 = new MoveCards
            {
                from = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Deck), Explicit(6)),
                moveToPos = EntityPosition.Hand,
                subActionName = "Draw 6 cards"
            };
            draw6.conditions.Add(Compare(NumberConditional.ConditionalType.NotEqual,
                CountPrizes(EntityCategory.SelfPlayer), Explicit(6)));
            action.subActions.Add(draw6);
            return action;
        }

        private static CardAction BuildHilda(string displayName, string cardId)
        {
            var action = NewTrainerAction(displayName, cardId);
            var evoFilters = new EntityFilter[]
            {
                FormatFilter(CardFormat.Pokemon),
                EvolutionFilter()
            };
            action.subActions.Add(new MoveCards
            {
                from = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Deck),
                    selection: Selection(0, 1, evoFilters)),
                moveToPos = EntityPosition.Hand,
                revealCardToOwner = true,
                revealCardToOpponent = true,
                subActionName = "Search deck for an Evolution Pokemon"
            });
            var energyFilters = new EntityFilter[]
            {
                FormatFilter(CardFormat.BasicEnergy, CardFormat.SpecialEnergy)
            };
            action.subActions.Add(new MoveCards
            {
                from = Group(Loc(EntityCategory.SelfPlayer, EntityPosition.Deck),
                    selection: Selection(0, 1, energyFilters)),
                moveToPos = EntityPosition.Hand,
                revealCardToOwner = true,
                revealCardToOpponent = true,
                shuffleFromLocation = true,
                subActionName = "Search deck for an Energy card"
            });
            return action;
        }

        // ---------------- helper builders ----------------

        private static EntityLocation Loc(EntityCategory category, params EntityPosition[] positions)
        {
            var loc = new EntityLocation { category = category };
            if (positions != null)
            {
                foreach (var p in positions) loc.entityPositions.Add(p);
            }
            return loc;
        }

        private static EntityGrouping Group(EntityLocation location, NumberVariableTotal groupingSize = null,
            EntitySelectionSettings selection = null)
        {
            var g = new EntityGrouping();
            g.entityLocations.Add(location);
            if (groupingSize != null) g.groupingSize = groupingSize;
            if (selection != null) g.entitySelectionSettings = selection;
            return g;
        }

        private static NumberVariableTotal Explicit(int value)
        {
            return new SingleVariableTotal
            {
                value1 = new ExplicitNumberVariable { explicitValue = value }
            };
        }

        private static NumberVariableTotal Count(EntityGrouping grouping)
        {
            return new SingleVariableTotal
            {
                value1 = new CardCountVariable { cardGrouping = grouping }
            };
        }

        private static NumberVariableTotal CountPrizes(EntityCategory category)
        {
            return Count(Group(Loc(category, EntityPosition.Prize)));
        }

        private static NumberConditional Compare(NumberConditional.ConditionalType op,
            NumberVariableTotal left, NumberVariableTotal right)
        {
            return new NumberConditional
            {
                conditionalType = op,
                value1 = left,
                value2 = right
            };
        }

        private static ExistenceConditional Exist(EntityCategory category, EntityPosition position,
            params EntityFilter[] filters)
        {
            var g = Group(Loc(category, position));
            if (filters != null)
            {
                foreach (var f in filters) g.groupFilters.Add(f);
            }
            return new ExistenceConditional { entity = g };
        }

        private static ActionConditional PreviousSubActionSucceeded()
        {
            return new ActionConditional
            {
                conditionalType = ActionConditional.ConditionalType.SubActionSuccessState,
                actionType = ActionType.NONE
            };
        }

        private static CardFilter FormatFilter(params CardFormat[] formats)
        {
            var f = new CardFilter { filterType = CardFilter.CardFilterType.CardFormat };
            foreach (var fmt in formats) f.cardFormats.Add(fmt);
            return f;
        }

        private static CardFilter StageFilter(CardStage stage)
        {
            var f = new CardFilter { filterType = CardFilter.CardFilterType.CardStage };
            f.cardStages.Add(stage);
            return f;
        }

        private static CardFilter HpFilter(NumberConditional.ConditionalType op, int value)
        {
            return new CardFilter
            {
                filterType = CardFilter.CardFilterType.CardMaxHp,
                numberConditionalType = op,
                compareValueTotal = Explicit(value)
            };
        }

        private static CardFilter EvolutionFilter()
        {
            return new CardFilter { filterType = CardFilter.CardFilterType.IsEvolutionPokemon };
        }

        private static CardFilter NoRuleBoxFilter()
        {
            return new CardFilter
            {
                filterType = CardFilter.CardFilterType.CardHasRuleBox,
                notFilter = true
            };
        }

        private static EntitySelectionSettings Selection(int min, int max, params EntityFilter[] filters)
        {
            return Selection(min, max, "move_number", filters);
        }

        private static EntitySelectionSettings Selection(int min, int max, string selectionKey,
            params EntityFilter[] filters)
        {
            var sel = new EntitySelectionSettings
            {
                maxSelectionAmount = Explicit(max),
                minSelectionAmount = Explicit(min),
                selectionPlayer = EntityCategoryPlayerSubset.SelfPlayer,
                plLocID = string.IsNullOrEmpty(selectionKey) ? "move_number" : selectionKey,
                clientCardFocusTargets = new EntityGrouping()
            };
            var group = new SelectionGroupSettings
            {
                maxSelectionAmount = Explicit(max),
                minSelectionAmount = Explicit(min)
            };
            if (filters != null)
            {
                foreach (var f in filters) group.choiceFilters.Add(f);
            }
            sel.selectionGroupSettings.Add(group);
            sel.SetID();
            return sel;
        }
    }
}

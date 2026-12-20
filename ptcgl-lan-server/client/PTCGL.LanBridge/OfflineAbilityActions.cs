using System;
using System.Collections.Generic;
using CardDatabase.DataAccess;
using MatchLogic;

namespace Ptcgl.LanBridge
{
    /// <summary>
    /// Builds simplified CardSource useActions for common Pokémon abilities used by the
    /// offline Test Deck. Real card definitions come from the official gameserver; this is
    /// a fallback for the built-in LAN server while no rainier-data snapshot is present.
    /// </summary>
    internal static class OfflineAbilityActions
    {
        public static CardAction Build(CardDataRow row, string englishName, string actionSourceId,
            string cardId, Action<string> logWarning = null)
        {
            try
            {
                var key = Normalize(englishName);
                if (key.Contains("recon directive"))
                {
                    return BuildReconDirective("[Ability] Recon Directive", actionSourceId);
                }
            }
            catch (Exception ex)
            {
                if (logWarning != null)
                {
                    try { logWarning("ability action build failed for '" + englishName + "': " + ex.Message); } catch { }
                }
            }
            return null;
        }

        private static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace('\u00e9', 'e').Replace('\u00c9', 'E');
            return s.Trim().ToLowerInvariant();
        }

        private static CardAction BuildReconDirective(string actionName, string actionSourceId)
        {
            var action = new CardAction
            {
                actionGuid = Guid.NewGuid().ToString(),
                actionSourceID = actionSourceId ?? "0",
                actionName = actionName,
                actionType = ActionType.Ability,
                actionProperties = new List<ActionProperties> { ActionProperties.NormalAbility }
            };
            action.conditions.Add(Exist(EntityCategory.SelfPlayer, EntityPosition.Deck));

            // Look at the top 2 cards and put 1 of them into hand.
            var topTwo = new EntityGrouping
            {
                entityLocations = new List<EntityLocation> { Loc(EntityCategory.SelfPlayer, EntityPosition.Deck) },
                groupingSize = Explicit(2),
                groupingPosition = GroupPosition.Front,
                entitySelectionSettings = Selection(1, 1)
            };
            action.subActions.Add(new MoveCards
            {
                from = topTwo,
                moveToPos = EntityPosition.Hand,
                revealCardToOwner = true,
                revealCardToOpponent = true,
                subActionName = "Look at the top 2 cards and put 1 into your hand"
            });

            // Put the remaining card on the bottom of the deck.
            var topOne = new EntityGrouping
            {
                entityLocations = new List<EntityLocation> { Loc(EntityCategory.SelfPlayer, EntityPosition.Deck) },
                groupingSize = Explicit(1),
                groupingPosition = GroupPosition.Front
            };
            action.subActions.Add(new MoveCards
            {
                from = topOne,
                moveToPos = EntityPosition.DeckBottom,
                subActionName = "Put the other card on the bottom of your deck"
            });

            action.subActions.Add(BuildAbilityUseBlock(actionName));
            return action;
        }

        private static ApplyStatusEffect BuildAbilityUseBlock(string actionName)
        {
            var block = new BlockCardActions
            {
                effectTag = BlockCardActions.EffectTag.BlockCardActions,
                blockedCardActions = ActionType.NONE,
                blockedAttackProperties = ActionProperties.NONE,
                blockedCardFormats = CardFormat.NONE,
                blockedSpecificAction = new SingleStringTotal
                {
                    stringVariable = new ExplicitStringVariable { explicitValue = actionName }
                },
                statusEffectType = StatusEffectKey.BlockCardActions,
                statusEffectApplicationType = StatusEffectApplicationType.Ability,
                affectedTargets = new EntityGrouping
                {
                    entityLocations = new List<EntityLocation>
                    {
                        Loc(EntityCategory.SelfPlayer, EntityPosition.Active),
                        Loc(EntityCategory.SelfPlayer, EntityPosition.Bench)
                    },
                    groupFilters = new List<EntityFilter>
                    {
                        new ActionFilter
                        {
                            filterType = ActionFilter.ActionFilterType.CardHasAction,
                            stringVariableTotal = new SingleStringTotal
                            {
                                stringVariable = new ExplicitStringVariable { explicitValue = actionName }
                            }
                        }
                    },
                    groupingSize = new AllNumberVariableTotal()
                },
                duration = PlayerDuration.UntilEndOfThisTurn
            };
            return new ApplyStatusEffect
            {
                statusEffect = block,
                target = new EntityGrouping
                {
                    entityLocations = new List<EntityLocation> { Loc(EntityCategory.SelfPlayer, EntityPosition.User) },
                    groupingSize = new AllNumberVariableTotal()
                },
                subActionName = "Block use of this ability this turn"
            };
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

        private static NumberVariableTotal Explicit(int value)
        {
            return new SingleVariableTotal
            {
                value1 = new ExplicitNumberVariable { explicitValue = value }
            };
        }

        private static ExistenceConditional Exist(EntityCategory category, EntityPosition position,
            params EntityFilter[] filters)
        {
            var g = new EntityGrouping();
            g.entityLocations.Add(Loc(category, position));
            if (filters != null)
            {
                foreach (var f in filters) g.groupFilters.Add(f);
            }
            return new ExistenceConditional { entity = g };
        }

        private static EntitySelectionSettings Selection(int min, int max)
        {
            var sel = new EntitySelectionSettings
            {
                maxSelectionAmount = Explicit(max),
                minSelectionAmount = Explicit(min),
                selectionPlayer = EntityCategoryPlayerSubset.SelfPlayer,
                plLocID = "move_number",
                clientCardFocusTargets = new EntityGrouping()
            };
            var group = new SelectionGroupSettings
            {
                maxSelectionAmount = Explicit(max),
                minSelectionAmount = Explicit(min)
            };
            sel.selectionGroupSettings.Add(group);
            sel.SetID();
            return sel;
        }
    }
}

using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class WaitForRaid() : CastHold(21, 11)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        var game = cast.Game;
        var self = cast.Self;
        if (game.CurrentPhase != StepStateType.PreCombatMain || game.ActivePlayer != self || !game.CombatStillAhead
            || cast.Alternative is not null || cast.Card.Zone != ZoneType.Hand
            || game.TurnState?.CreaturesDeclaredAsAttackersBy(self) > 0
            || cast.Card is not Permanent card)
            return false;

        if (HasRaid(card)) return CanAttackAnOpponent(game, self);
        // CR 603.4, 700.4: combat can still bring the death or departure the entry asks. Without haste, waiting
        // costs no attack.
        if (AwaitsADeath(card, self) && !CombatAbilities.HasHaste(card) && CastJudge.AttackMayQualify(game, needsDeath: true))
            return true;

        // The mana goes to a waiting creature after the attack, not to one that crowds it out before the attack.
        var hand = self.Zones.Hand.CardsView;
        for (var index = 0; index < hand.Count; index++)
            if (hand[index] is Permanent waiting && HasRaid(waiting))
                return CurrentCharacteristics.IsCreature(card) && !CombatAbilities.HasHaste(card)
                    && CanAttackAnOpponent(game, self) && CrowdsOut(game, self, card, hand);
        return false;
    }

    // CR 603.4, 508.6: a creature can use its conditional entry trigger after an attack this turn.
    private static bool HasRaid(Permanent permanent)
    {
        if (permanent.Definition is not { } definition) return false;
        var face = definition.AnnouncedFace(permanent) ?? definition.Faces[0];
        for (var index = 0; index < face.Abilities.Count; index++)
        {
            if (face.Abilities[index] is TriggeredAbilityDef
            {
                When: TriggerDef.EntersSelf,
                If: ConditionDef.YouAttackedWithAtLeast { Creatures: 1 } or ConditionDef.CountAtLeast
                {
                    Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.YourAttackers }, Minimum: 1,
                },
            })
                return true;
        }
        return false;
    }

    private static bool AwaitsADeath(Permanent permanent, Player self)
    {
        if (permanent.Definition is not { } definition) return false;
        var face = definition.AnnouncedFace(permanent) ?? definition.Faces[0];
        for (var index = 0; index < face.Abilities.Count; index++)
        {
            if (face.Abilities[index] is TriggeredAbilityDef { When: TriggerDef.EntersSelf, If: { } condition }
                && ConditionDef.AsksADeath(condition) && !condition.Holds(permanent, self))
                return true;
        }
        return false;
    }

    // A dearer creature is the better use of the mana, before or after the attack.
    private static bool CrowdsOut(GameContext game, Player self, Permanent card, IReadOnlyList<ICard> hand)
    {
        var search = Payments.PaymentContext.For(self).Search;
        ManaCost? first = null;
        foreach (var waiting in hand.OfType<Permanent>())
        {
            if (!HasRaid(waiting) || CurrentCharacteristics.ManaValue(waiting) < CurrentCharacteristics.ManaValue(card)) continue;
            var cost = CostReduction.TotalCost(waiting, self, game.AllPlayers, activePlayer: self);
            if (search.CanAfford(self, cost, waiting) && !search.CanAfford(self,
                cost.Combine(first ??= CostReduction.TotalCost(card, self, game.AllPlayers, activePlayer: self)), waiting))
                return true;
        }
        return false;
    }

    private static bool CanAttackAnOpponent(GameContext game, Player self)
    {
        var state = self.Game;
        var opponents = game.AllPlayers.Where(player => player != self && player.IsInGame
            && state?.AreOpponents(self.Id, player.Id) != false).ToArray();
        var effects = state?.Services.Effects;
        return self.Zones.Battlefield.CardsView.OfType<Permanent>().Any(creature =>
            CombatDeclarationRules.AttackerReason(creature, self, effects) is null
            && CombatDeclarationRules.DefendersFor(creature, opponents, effects).Count > 0);
    }
}

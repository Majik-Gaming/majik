using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 701.17b, 704.5b. Value public returns and reserve the next draw when taking cards out of a library.</summary>
internal static class MillHandPolicy
{
    internal static bool Holds(GameContext game, ICard card, EffectDef? effect, bool entry = false)
    {
        if (effect is not EffectDef.MillThenTake
            && effect is not EffectDef.Instructions
                { Steps: [EffectDef.Mill, EffectDef.ReturnFromGraveyard { HandChoice: not null }] })
            return false;

        var self = game.Self;
        if (self.Replacements?.SavesFromEmptyLibrary(self) == true) return false;
        var probe = new LibraryTakeProbe(self, card, 0, game, []);
        var remaining = self.Zones.Library.Count - effect.CardsTakenFromLibrary(probe, self)
            - PairedDrawPolicy.CommittedTakes(game, self);
        if (remaining <= 0) return true;
        if (entry || remaining > 2 || effect is not EffectDef.Instructions
                { Steps: [_, EffectDef.ReturnFromGraveyard { HandChoice: { } choice }] })
            return false;

        // Unknown milled cards add no visible value when the library is already short.
        var lands = self.Zones.Battlefield.CardsView.Count(OutsideCardPolicy.IsLand);
        var needsLand = OutsideCardPolicy.NeedsLand(self, lands);
        var useful = 0;
        foreach (var candidate in self.Zones.Graveyard.CardsView)
        {
            if ((!CardKindPhrase.Matches(choice.Kind, candidate) && (choice.SecondKind is not { } second
                    || !CardKindPhrase.Matches(second, candidate))) || ReferenceEquals(card, candidate))
                continue;
            if (OutsideCardPolicy.IsLand(candidate) ? needsLand : CurrentCharacteristics.ManaValue(candidate) >= 3)
                return false;
            if (++useful == 2 && (choice.UpTo > 1 || choice.SecondKind is not null)) return false;
        }
        return true;
    }

    // CR 508.1, 508.3a, 704.5b. Reserve one draw across all mandatory attack mills unless
    // this combat wins or a requirement prevents the smaller declaration.
    internal static CombatPlan ReserveDraw(GameContext game, CombatPlan plan)
    {
        int? remaining = null;
        List<AttackerDeclaration>? kept = null;
        for (var i = 0; i < plan.Attackers.Count; i++)
        {
            var attack = plan.Attackers[i];
            var abilities = attack.Attacker.Abilities;
            var count = 0;
            for (var j = 0; j < abilities.Count; j++)
                if (abilities[j] is TriggeredAbility { Definition: { Optional: false, If: null,
                    When: TriggerDef.AttacksSelf { While: null }, Effect: EffectDef.MillThenTake take } })
                    count += take.Count;

            if (count > 0)
            {
                remaining ??= CastManaDrawPolicy.DrawsLeft(game, game.Self);
                if (count > remaining)
                {
                    if (kept is null && Wins(game, plan)) return plan;
                    kept ??= [.. plan.Attackers.Take(i)];
                    continue;
                }
                remaining -= count;
            }
            kept?.Add(attack);
        }
        if (kept is null) return plan;
        var smaller = plan with { Attackers = kept };
        return game.AttackDeclaration?.Check(smaller) is null ? smaller : plan;
    }

    private static bool Wins(GameContext game, CombatPlan plan) =>
        game.Opponents is [var last] && DamageEventCombatRisk.WinsThroughBlocks(game.Self, last,
            plan.Attackers.Where(attack => attack.DefendingPlayerOrPlaneswalker == last).Select(attack => attack.Attacker),
            [.. last.Zones.Battlefield.CardsView.Creatures().Where(creature => !creature.IsTapped)]);

    internal static IReadOnlyList<ICard> BestReturns(Player chooser, IReadOnlyList<ICard> eligible, int maximum)
    {
        if (eligible.Count == 0 || maximum <= 0) return [];
        if (eligible.Count <= maximum) return eligible;

        var (lands, colors) = OutsideCardPolicy.ManaFor(chooser);
        var needsLand = OutsideCardPolicy.NeedsLand(chooser, lands);
        var picks = new List<ICard>(maximum);
        while (picks.Count < maximum)
        {
            ICard? best = null;
            (int Rank, int Price) worth = (-1, 0);
            foreach (var card in eligible)
            {
                if (picks.Contains(card)) continue;
                var rank = needsLand && OutsideCardPolicy.IsLand(card) ? 4
                    : OutsideCardPolicy.Rank(chooser, card, lands, colors, nextTurn: true);
                // When neither spell is in reach, prefer the smaller shortfall.
                var price = CurrentCharacteristics.ManaValue(card) * (rank == 1 ? -1 : 1);
                if ((rank, price).CompareTo(worth) <= 0) continue;
                best = card;
                worth = (rank, price);
            }
            if (best is null) break;
            picks.Add(best);
            if (OutsideCardPolicy.IsLand(best)) needsLand = false;
        }
        return picks;
    }

    internal static ICard? Pick(GameContext game, IReadOnlyList<ICard> eligible)
    {
        var self = game.Self;
        if (game.LibraryDistribution?.FromMill != true) return TopSelection.Pick(self, eligible);
        var pick = BestReturns(self, eligible, 1).FirstOrDefault();
        if (pick is null || game.LibraryDistribution?.CounterInstead is not
            { IsPresentOnBattlefield: true, Controller: { } owner } source || owner != self
            || !OutsideCardPolicy.IsLand(pick)) return pick;

        var lands = self.Zones.Battlefield.CardsView.Count(OutsideCardPolicy.IsLand);
        if (OutsideCardPolicy.NeedsLand(self, lands)) return pick;
        if (lands >= OutsideCardPolicy.ShortOfLands && self.Zones.Hand.CardsView.Any(OutsideCardPolicy.IsLand))
            return null;

        // Even without a spare land, take the counter if it wins the duel.
        if (game.Opponents is not [var opponent] || opponent.HasLost || !source.IsEffectivelyCreature()
            || !OpponentThreat.CanAttackSeat(source, opponent)
            || opponent.Zones.Battlefield.CardsView.Any(card => card is Permanent blocker && blocker.IsEffectivelyCreature()
                && BlockLegality.CanBlock(blocker, source, self.Game?.Services.Effects)))
            return pick;

        var damage = CombatDamageAssignment.EstimateUnblockedDamage(source);
        return damage > 0 && opponent.LifeTotal == damage + 1 ? null : pick;
    }
}

internal sealed class HoldMillWithoutDraw() : CastHold(305, 305)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (MillHandPolicy.Holds(cast.Game, cast.Card, cast.Definition?.Effect)) return true;
        var abilities = cast.Card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is TriggeredAbility { MandatoryEntryEffect: { } entry, Definition.If: null }
                && MillHandPolicy.Holds(cast.Game, cast.Card, entry, entry: true)) return true;
        return false;
    }
}

internal sealed class SafeMillForHandActivation() : ActivationCheck(325, 325)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        ability is not ActivatedAbility { Source: ICard card, Definition: ActivatedAbilityDef { Effect: EffectDef.MillThenTake take } }
        || !MillHandPolicy.Holds(game, card, take);
}

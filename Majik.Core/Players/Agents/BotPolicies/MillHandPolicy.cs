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
    internal static bool Holds(GameContext game, ICard card, EffectDef? effect)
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
        if (remaining > 2 || effect is not EffectDef.Instructions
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
                var price = CurrentCharacteristics.ManaValue(card);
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
        var pick = TopSelection.Pick(self, eligible);
        if (pick is null || game.LibraryDistribution?.CounterInstead is not
            { IsPresentOnBattlefield: true, Controller: { } owner } source || owner != self
            || !OutsideCardPolicy.IsLand(pick)
            || OutsideCardPolicy.NeedsLand(self, self.Zones.Battlefield.CardsView.Count(OutsideCardPolicy.IsLand)))
            return pick;

        // Keep a redundant land only if the counter does not give the source enough damage to end a duel.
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
    internal override bool Holds(ref CastHoldQuestion cast) =>
        MillHandPolicy.Holds(cast.Game, cast.Card, cast.Definition?.Effect);
}

internal sealed class SafeMillForHandActivation() : ActivationCheck(325, 325)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        ability is not ActivatedAbility { Source: ICard card, Definition: ActivatedAbilityDef { Effect: EffectDef.MillThenTake take } }
        || !MillHandPolicy.Holds(game, card, take);
}

using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>A creature used to pay for a spell cannot also be saved by it (CR 601.2c, 601.2h).</summary>
internal static class ReturnSacrificeTrade
{
    internal static (EffectDef.ReturnToOwnersHand Effect, TargetSpec Target)? Reads(ICard spell) =>
        spell is Card { Definition.Faces: [{ Spell: {
            Effect: EffectDef.ReturnToOwnersHand { Who: Affected.Target { Slot: 0 }, WithAuras: null } effect,
            Targets: [{ Min: 0, Max: int.MaxValue, CountIsX: false } target]
        } }] } ? (effect, target) : null;

    internal static void PreferPayment(GameContext game, object? source, List<Permanent> ordered)
    {
        if (ordered.Count < 2 || source is not ICard spell || Reads(spell) is not { } reading) return;
        var (effect, target) = reading;
        var chooser = new TargetChooser(game.Self, spell, SourceIsSpell: true);
        var rescuable = new HashSet<object>(TargetEvaluator.Candidates(target, game, chooser), ReferenceEqualityComparer.Instance);
        var best = 0;
        var bestCost = int.MaxValue;
        for (var i = 0; i < ordered.Count; i++)
        {
            var candidate = ordered[i];
            if (DepartureWatchValue.DeathLoses(candidate)) continue;
            var cost = SacrificeTradePolicy.CostOfGivingUp(candidate);
            if (rescuable.Contains(candidate))
                cost += Math.Max(0, BounceWorth.Target(effect, game, candidate, null));
            if (cost < bestCost) (best, bestCost) = (i, cost);
        }
        if (best == 0) return;
        var first = ordered[best];
        ordered.RemoveAt(best);
        ordered.Insert(0, first);
    }

    internal static Permanent? Fodder(ICard spell, GameContext game)
    {
        if (Reads(spell) is null
            || game.SpellDefinitions?.Invoke(spell, game.Self)?.AdditionalCostsOrEmpty
                is not [ISacrificeChoiceCost { SacrificeCount: 1 } cost]) return null;
        var ordered = SacrificeTradePolicy.LeastValuableFirst(cost.EligiblePermanents(game.Self));
        PreferPayment(game, spell, ordered);
        return ordered.Count > 0 ? ordered[0] : null;
    }
}

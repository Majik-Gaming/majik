using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>CR 122.1: a named marker is worth putting on a permanent when its public abilities can use it.</summary>
public static class NamedCounterTargetPolicy
{
    internal static bool? Worth(ActivatedAbility ability, ActivatedAbilityDef frame, ICard source, GameContext game)
    {
        if (MarkerAt(frame.Effect, 0) is not { } put || frame.Targets is not [var target]) return null;
        var self = game.Self;
        var remainingOnSource = put.Count;
        foreach (var cost in ability.Costs)
        {
            if (cost is AdditionalCost { CostType: AdditionalCostType.Sacrifice, Permanent: { } paid } && paid == source)
                remainingOnSource = 0;
            if (cost is AdditionalCost { CostType: AdditionalCostType.RemoveCounters } remove && remove.CounterType == put.Counter)
                remainingOnSource -= remove.CounterAmount;
        }

        foreach (var candidate in TargetEvaluator.Candidates(target, game, new TargetChooser(self, source)))
            if (Value(candidate, candidate == source ? remainingOnSource : put.Count, put.Counter, self) > 0)
                return true;
        return false;
    }

    /// <summary>Rank the legal candidates from public battlefield abilities, for either bot.</summary>
    public static IReadOnlyList<object>? Pick(Player self, TargetRequest request)
    {
        if (MarkerAt(request.Effect, request.RequirementIndex) is not { } put) return null;
        Permanent? best = null;
        var bestValue = 0;
        foreach (var candidate in request.LegalCandidates)
        {
            var value = Value(candidate, put.Count, put.Counter, self);
            if (value <= bestValue) continue;
            best = (Permanent)candidate;
            bestValue = value;
        }

        return best is null ? null : [best];
    }

    private static EffectDef.PutCounters? MarkerAt(EffectDef? effect, int slot) =>
        effect is EffectDef.PutCounters { Who: Affected.Target { Distributive: false, JoinedSource: null } target } put
        && target.Slot == slot && CounterWords.Of(put.Counter) is { Kind: CounterWordKind.Marker } ? put : null;

    private static int Value(object candidate, int count, CounterType kind, Player self)
    {
        if (count <= 0 || candidate is not Permanent permanent || permanent.Controller != self) return 0;
        var value = 0;
        var before = permanent.Counters.Count(kind);
        if (kind == CounterType.Charge && StationPolicy.NextSymbol(permanent, before) is { } station)
            value = before + count >= station ? 3 : 1;

        foreach (var ability in permanent.EffectiveAbilities)
        {
            // A mana output that scales with charge counters is valuable even without a threshold.
            if (kind == CounterType.Charge && ability is ManaAbility { OutputRead.From: ManaReadFrom.SourceCounters })
                value = Math.Max(value, 2);
            if (ability is not IActivatedAbility activated || activated is ActivatedAbility { Definition: ActivatedAbilityDef
                { Effect: EffectDef.PutCounters { Who: Affected.Target } } }) continue;
            foreach (var cost in activated.Costs)
            {
                var need = cost switch
                {
                    AdditionalCost { CostType: AdditionalCostType.RemoveCounters } remove when remove.CounterType == kind
                        => remove.CounterAmount,
                    RemoveChargeCounterCost charge when kind == CounterType.Charge => charge.Amount,
                    _ => 0,
                };
                if (need > 0) value = Math.Max(value, before + count >= need ? 2 : 1);
            }
        }
        return value > 0 && self.Replacements?.Prohibits(new CounterAddIntent(permanent, kind, count) { PutBy = self }) == true
            ? 0 : value;
    }
}

using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>CR 601.2c–d: fit useful targets to the damage budget and assign each selected target a positive share.</summary>
public static class DividedDamagePolicy
{
    /// <summary>Choose recipients for a fixed divided-damage slot. Return null for other target requests.</summary>
    public static IReadOnlyList<object>? Pick(Player self, TargetRequest request) =>
        request is { MinTargets: 0, CopyRetarget: null, Effect: EffectDef.DivideDamage { Amount: QuantityDef.Fixed amount } }
            ? Pick(self, request.LegalCandidates, amount.Value) : null;

    /// <summary>Whether a spell that only divides a fixed amount has a recipient this policy would pick. It may be cast with no
    /// target (CR 115.6), and then does nothing.</summary>
    internal static bool HasAim(GameContext game, ICard card, SpellDefinition definition) =>
        definition.Effect is not EffectDef.DivideDamage { Amount: QuantityDef.Fixed amount } divided
        || Pick(game.Self, TargetEvaluator.Candidates(definition.TargetRequests[divided.TargetSlot].Spec, game,
            new TargetChooser(game.Self, card, SourceIsSpell: true)), amount.Value).Count > 0;

    private static IReadOnlyList<object> Pick(Player self, IReadOnlyList<object> candidates, int total)
    {
        var chosen = new List<object>();
        Player? opponent = null;
        object? fallback = null;
        var remaining = total;
        foreach (var target in candidates)
        {
            if (target is Player player && ContextOpponents.AreOpposed(self, player))
            {
                if (player.LifeTotal <= total) return [player];
                if (opponent is null || player.LifeTotal < opponent.LifeTotal) opponent = player;
            }
            else if (target is Permanent permanent && (permanent.Controller ?? permanent.Owner) is { } controller
                && ContextOpponents.AreOpposed(self, controller) && Finish(permanent) is { } cost)
            {
                fallback ??= permanent;
                if (cost <= remaining)
                {
                    chosen.Add(permanent);
                    remaining -= cost;
                }
            }
        }

        if (remaining > 0 && opponent is not null) chosen.Add(opponent);
        else if (chosen.Count == 0 && fallback is not null) chosen.Add(fallback);
        return chosen;
    }

    /// <summary>Divide <paramref name="total"/> among the targets of any division: what finishes each in turn while the points
    /// last, at least 1 for each, and the rest to a player, else to the first.</summary>
    internal static IReadOnlyList<int> Split(int total, IReadOnlyList<object> targets)
    {
        if (targets.Count == 0) return [];
        // Not a legal announcement (CR 601.2d); the judge of the answer says so.
        if (total < targets.Count) return DamageDivisionDefaults.EvenSplit(total, targets.Count);
        var shares = new int[targets.Count];
        Array.Fill(shares, 1);
        var remaining = total - shares.Length;
        var remainderTarget = 0;
        for (var index = 0; index < targets.Count; index++)
        {
            if (targets[index] is Player player)
            {
                remainderTarget = index;
                var lethal = Math.Max(0, player.LifeTotal - 1);
                if (lethal > remaining) continue;
                shares[index] += lethal;
                remaining -= lethal;
            }
            else if (targets[index] is Permanent permanent && Finish(permanent) is { } cost && cost - 1 <= remaining)
            {
                shares[index] = cost;
                remaining -= cost - 1;
            }
        }
        shares[remainderTarget] += remaining;
        return shares;
    }

    internal static int? Finish(Permanent permanent)
    {
        if (permanent.IsEffectivelyCreature())
            return permanent.HasEffectiveKeyword("Indestructible") ? null
                : Math.Max(1, permanent.GetEffectiveToughness() - permanent.MarkedDamage);
        if (permanent.GetEffectiveLoyalty() is { } loyalty) return Math.Max(1, loyalty);
        return permanent.IsBattle
            ? Math.Max(1, permanent.Counters.Count(CounterType.Defense)) : null;
    }
}

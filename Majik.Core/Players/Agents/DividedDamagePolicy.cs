using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>CR 601.2c–d: fit useful targets to the damage budget and assign each selected target a positive share.</summary>
public static class DividedDamagePolicy
{
    /// <summary>Choose recipients for a fixed divided-damage slot. Return null for other target requests.</summary>
    public static IReadOnlyList<object>? Pick(Player self, TargetRequest request) =>
        request is { MinTargets: 0, CopyRetarget: null, Effect: EffectDef.DivideDamage { Amount: QuantityDef.Fixed amount } }
            ? Pick(self, request.LegalCandidates, amount.Value) : null;

    private static IReadOnlyList<object> Pick(Player self, IReadOnlyList<object> candidates, int total)
    {
        var chosen = new List<object>();
        Player? opponent = null;
        object? fallback = null;
        var remaining = total;
        foreach (var target in candidates)
        {
            if (target is Player player && player != self)
            {
                if (player.LifeTotal <= total) return [player];
                if (opponent is null || player.LifeTotal < opponent.LifeTotal) opponent = player;
            }
            else if (target is Permanent permanent && (permanent.Controller ?? permanent.Owner) != self
                && Finish(permanent) is { } cost)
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

    internal static IReadOnlyList<int> Split(int total, IReadOnlyList<object> targets)
    {
        if (targets.Count == 0) return [];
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

    private static int? Finish(Permanent permanent)
    {
        if (permanent.IsEffectivelyCreature())
            return permanent.HasEffectiveKeyword("Indestructible") ? null
                : Math.Max(1, permanent.GetEffectiveToughness() - permanent.MarkedDamage);
        if (permanent.GetEffectiveLoyalty() is { } loyalty) return Math.Max(1, loyalty);
        return permanent.IsBattle
            ? Math.Max(1, permanent.Counters.Count(CounterType.Defense)) : null;
    }
}

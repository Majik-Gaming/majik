using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>
/// When a bot activates an ability whose whole effect destroys or exiles a group (CR 701.8, 701.13), shared by every bot:
/// only when what opponents would lose is worth more than what the bot would, its own source among it (in the group, or
/// sacrificed for the cost), plus what the other costs take for good. A destroyed group spares what is indestructible
/// (CR 702.12b). It reads the battlefield only, a face-down permanent as the 2/2 everyone sees (CR 708.2a). A cost that
/// sacrifices a chosen permanent is judged by <see cref="CreatureSacrificeActivationPolicy"/>.
/// </summary>
public static class GroupRemovalPolicy
{
    /// <summary>Whether this policy judges <paramref name="ability"/>.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent }
        && GroupOf(frame.Effect) is not null && !ability.Costs.OfType<ISacrificeChoiceCost>().Any()
        || IsCyclingSweep(ability);

    /// <summary>CR 702.29c: the discard pays for a separate group-removal trigger.</summary>
    public static bool IsCyclingSweep(IActivatedAbility ability) => CycleSweep(ability) is not null;

    private static EffectDef.Destroy? CycleSweep(IActivatedAbility ability) =>
        TriggerDef.SelfCycles.RequiredBy(ability)?.Effect is EffectDef.Destroy { Who: Affected.Each } sweep
            && GroupOf(sweep) is not null ? sweep : null;

    /// <summary>False when <paramref name="ability"/> is judged here and is not worth activating now.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (ability is not ActivatedAbility activation) return true;
        if (CycleSweep(activation) is { Who: Affected.Each sweep })
            return (activation.Definition is CyclingDef { Quality.Count: > 0 } || game.Self.Zones.Library.Count > 0)
                && Favourable(sweep.Foreseen(activation, game).Where(static p => !CombatAbilities.HasIndestructible(p)), game);
        if (!Judges(activation)) return true;
        var frame = (ActivatedAbilityDef)activation.Definition!;
        var source = (Permanent)activation.Source;
        var group = GroupOf(frame.Effect)!;
        var destroys = frame.Effect is EffectDef.Destroy;

        var leaving = group.Foreseen(activation, game)
            .Where(p => !destroys || !CombatAbilities.HasIndestructible(p))
            .ToHashSet();
        if (frame.Costs.Any(cost => cost is CostDef.SacrificeSelf)) leaving.Add(source);

        // The source is counted once, among what leaves, however it goes.
        var paid = frame.Costs.Where(cost => cost is not CostDef.SacrificeSelf).Sum(cost => cost.PointsGivenUp(source));
        return Favourable(leaving, game, paid);
    }

    /// <summary>CR 603.6a, 608.2h. Compare the public permanents the entrant would remove with the same valuation used
    /// for other group removal. An even trade still puts a permanent into play. Linked exile can give the group back.</summary>
    internal static bool WorthEntering(EffectDef effect, Permanent entrant, Player self, IReadOnlyList<Player> players)
    {
        if (effect is EffectDef.Exile { ForLinked: true } || GroupOf(effect) is not { } group
            || group.ManaValue?.Value == QuantityDef.AnnouncedX)
            return true;

        var loss = 0.0;
        foreach (var player in players)
            foreach (var held in player.Zones.Battlefield.CardsView)
            {
                if (held is not Permanent { IsPresentOnBattlefield: true } permanent || ReferenceEquals(entrant, permanent)
                    || !group.Includes(permanent, self)) continue;
                if (effect is EffectDef.Destroy destroy && (CombatAbilities.HasIndestructible(permanent)
                    || !destroy.CantBeRegenerated && permanent.HasRegenerationShield)) continue;
                loss += Loss(permanent, self);
            }
        return loss <= 0;
    }

    private static bool Favourable(IEnumerable<Permanent> leaving, GameContext game, double paid = 0)
    {
        foreach (var permanent in leaving)
            paid += Loss(permanent, game.Self);
        return paid < 0;
    }

    private static int Loss(Permanent permanent, Player self) => permanent.Controller == self
        ? SacrificeTradePolicy.GiveUpValue(permanent)
        : -SacrificeTradePolicy.Value(permanent);

    // The record says which group it removes; a sequence that only holds a removal is not judged here, nor a group the
    // announced X sizes, which is not known before it is announced (EffectDef.DescribeXGroup).
    private static Affected.Each? GroupOf(EffectDef effect) =>
        effect is EffectDef.Destroy or EffectDef.Exile && effect.DescribeXGroup() is null ? effect.Removes : null;
}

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
        && GroupOf(frame.Effect) is not null && !ability.Costs.OfType<ISacrificeChoiceCost>().Any();

    /// <summary>False when <paramref name="ability"/> is judged here and is not worth activating now.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (!Judges(ability)) return true;
        var activation = (ActivatedAbility)ability;
        var frame = (ActivatedAbilityDef)activation.Definition!;
        var source = (Permanent)activation.Source;
        var group = GroupOf(frame.Effect)!;
        var destroys = frame.Effect is EffectDef.Destroy;

        var leaving = group.Foreseen(activation, game)
            .Where(p => !destroys || !CombatAbilities.HasIndestructible(p))
            .ToHashSet();
        if (frame.Costs.Any(cost => cost is CostDef.SacrificeSelf)) leaving.Add(source);

        var theirs = leaving.Where(p => p.Controller != game.Self).Sum(SacrificeTradePolicy.Value);
        // The source is counted once, among what leaves, however it goes.
        var paid = frame.Costs.Where(cost => cost is not CostDef.SacrificeSelf).Sum(cost => cost.PointsGivenUp(source));
        return theirs > paid + leaving.Where(p => p.Controller == game.Self).Sum(SacrificeTradePolicy.GiveUpValue);
    }

    // The record says which group it removes; a sequence that only holds a removal is not judged here, nor a group the
    // announced X sizes, which is not known before it is announced (EffectDef.DescribeXGroup).
    private static Affected.Each? GroupOf(EffectDef effect) =>
        effect is EffectDef.Destroy or EffectDef.Exile && effect.DescribeXGroup() is null ? effect.Removes : null;
}

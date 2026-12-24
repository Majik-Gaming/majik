using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>
/// When a bot activates an ability whose whole effect is damage to one chosen target (CR 115.4, 120), and what it aims it at,
/// shared by every bot. Only an opponent or an opponent's permanent is worth it: the bot's own are legal targets too (CR
/// 115.1), so with nothing else there it would have to hit itself. An ability that sacrifices its source is used only when
/// it takes an opponent out or fells a permanent worth at least what is given up, unless the source is leaving anyway. A
/// cost that sacrifices a chosen permanent is weighed by <see cref="CreatureSacrificeActivationPolicy"/>. Not a rule of the
/// game: activating stays legal (CR 602.2), only the bot does not propose it.
/// </summary>
public static class TargetedDamageActivationPolicy
{
    /// <summary>False when <paramref name="ability"/> is judged here and nothing of an opponent's is worth it now.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(game);
        return Judged(ability) is not { } judged || Choice(judged.Frame, judged.Ability, judged.Source, game) is not null;
    }

    /// <summary>What the bot must target for <paramref name="action"/> to buy what it was judged by, or null.</summary>
    public static object? AimOf(PriorityAction? action, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return action is PriorityAction.ActivateAbility a && Judged(a.Ability) is { } judged
            ? Choice(judged.Frame, judged.Ability, judged.Source, game) : null;
    }

    /// <summary>Whether the frame is such damage: one target and no other effect.</summary>
    private static bool Deals(ActivatedAbilityDef frame) =>
        frame is { Effect: EffectDef.DealDamage { Recipient: Affected.Target, Players: DamagedPlayers.None, Dealer: null },
            Targets.Count: 1 };

    private static (ActivatedAbilityDef Frame, ActivatedAbility Ability, ICard Source)? Judged(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: ICard source } concrete && Deals(frame)
            && !ability.Costs.OfType<Costs.ISacrificeChoiceCost>().Any()
            ? (frame, concrete, source) : null;

    private static object? Choice(ActivatedAbilityDef frame, ActivatedAbility ability, ICard source, GameContext game)
    {
        var amount = ((EffectDef.DealDamage)frame.Effect).Amount is QuantityDef.Fixed number ? number.Value : (int?)null;
        var sacrifices = frame.Costs.Any(c => c is CostDef.SacrificeSelf)
            && source is Permanent leaving && !SacrificeSituation.IsDoomed(leaving);
        var lethalTouch = source is Permanent touch && CombatAbilities.HasDeathtouch(touch);
        var theirs = TargetCollection.ResolveLivePool(ability.TargetRequests[0], game, synthesizeWhenEmpty: true, source)
            .Where(o => SacrificeGain.CanTarget(o, game.Self, source))
            .Where(o => o switch
            {
                Player p => !ReferenceEquals(p, game.Self) && !p.HasLost,
                Permanent p => !ReferenceEquals(p.Controller, game.Self) && !SacrificeSituation.IsDoomed(p),
                _ => false,
            })
            .ToList();

        // The opponents it may target, the greatest threat first.
        var opponents = OpponentThreat.Rank(game, game.Self).Select(r => r.Opponent).Where(theirs.Contains).ToList();

        if (amount is { } n)
        {
            if (opponents.Where(p => p.LifeTotal <= n).ToList() is [var out_, ..]) return out_;
            var felled = theirs.OfType<Permanent>().Where(p => Fells(p, n, lethalTouch)).MaxBy(SacrificeTradePolicy.Value);
            if (felled is not null
                && (!sacrifices || SacrificeTradePolicy.Value(felled) >= SacrificeTradePolicy.CostOfGivingUp((Permanent)source)))
                return felled;
        }

        // The source is worth more than damage that takes nothing with it. An X is chosen after the judgement, so a
        // sacrificing X ability is held until the source is leaving.
        if (sacrifices) return null;
        if (opponents is [var greatest, ..]) return greatest;
        return (object?)theirs.OfType<Permanent>().FirstOrDefault(p => CurrentTypes.HasType(p, CardType.Planeswalker));
    }

    // CR 704.5g, 704.5h, 704.5i: what that much damage from this source puts into a graveyard.
    private static bool Fells(Permanent permanent, int amount, bool deathtouch)
    {
        if (CurrentTypes.HasType(permanent, CardType.Planeswalker))
            return permanent.Counters.Count(CounterType.Loyalty) <= amount;
        return permanent.IsEffectivelyCreature() && !CombatAbilities.HasIndestructible(permanent)
            && (deathtouch || permanent.GetEffectiveToughness() - permanent.MarkedDamage <= amount);
    }
}

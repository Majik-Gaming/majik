using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Values a bound instruction from public state and the targets the rules offer.</summary>
public static class InstructionWorth
{
    public static int? Target(EffectDef? effect, GameContext game, object candidate) => effect switch
    {
        EffectDef.LoseLife { Who: LifeLosers.Target, Amount: QuantityDef.Fixed amount } when candidate is Player player
            => LifeLossWorth.For(game.Self, player, amount.Value),
        EffectDef.Regenerate when candidate is Permanent permanent => RegenerationWorth.For(game, permanent),
        _ => null,
    };

    internal static bool Prefers(object candidate, int value, object? current, int currentValue) =>
        current is null || value > currentValue || value == currentValue
            && candidate is Player player && current is Player before && player.LifeTotal < before.LifeTotal;

    internal static bool Values(EffectDef effect) =>
        effect is EffectDef.Regenerate or EffectDef.LoseLife { Amount: QuantityDef.Fixed }
        || FixedOpponentDamage.HasShape(effect);

    internal static (int Value, object? Aim)? OfActivation(ActivatedAbility ability, GameContext game,
        Func<Permanent, bool>? givesUp = null)
    {
        if (ability is not { Definition: ActivatedAbilityDef frame, Source: ICard source }) return null;
        if (!Values(frame.Effect)) return null;
        if (frame.Targets is [var target])
        {
            var candidates = TargetEvaluator.Candidates(target, game, new TargetChooser(game.Self, source));
            var best = (Value: 0, Aim: (object?)null);
            foreach (var candidate in candidates)
            {
                if (candidate is Permanent p && givesUp?.Invoke(p) == true) continue;
                var value = Target(frame.Effect, game, candidate) ?? 0;
                if (value > 0 && Prefers(candidate, value, best.Aim, best.Value)) best = (value, candidate);
            }
            return best;
        }

        return (frame.Effect switch
        {
            EffectDef.LoseLife { Who: LifeLosers.EachOpponent, Amount: QuantityDef.Fixed amount } =>
                game.AllPlayers.Where(p => ContextOpponents.AreOpposed(game.Self, p) && !p.HasLost)
                    .Sum(p => LifeLossWorth.For(game.Self, p, amount.Value)),
            EffectDef.DealDamage { Amount: QuantityDef.Fixed amount } => OpponentDamageWorth.For(game, source, amount.Value),
            EffectDef.Regenerate { Who: Affected.ThisObject } when source is Permanent p && givesUp?.Invoke(p) != true =>
                RegenerationWorth.For(game, p),
            EffectDef.Regenerate { Who: Affected.Each each } => RegenerationWorth.ForGroup(game, each, givesUp),
            _ => 0,
        }, null);
    }

    public static int? ActivationGain(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef { Effect: var effect } } concrete
            || !Values(effect) || ability.Costs.Any(cost => cost is ISacrificeChoiceCost)) return null;
        var source = ability.Source as Permanent;
        var selfSacrifice = concrete.Definition is ActivatedAbilityDef frame && frame.Costs.Any(c => c is CostDef.SacrificeSelf);
        if (OfActivation(concrete, game, selfSacrifice ? p => p == source : null) is not { } judged) return null;
        var price = selfSacrifice && source is not null ? SacrificeTradePolicy.CostOfGivingUp(source) : 0;
        if (ability.Costs.OfType<IChooseCardToDiscardCost>().FirstOrDefault()?.EligibleDiscards(game.Self) is { Count: > 0 } hand
            && !DiscardCostPolicy.IsSurplusLand(game.Self, DiscardCostPolicy.Choose(game.Self, hand)))
            price += CreatureSacrificeActivationPolicy.PointsPerCard;
        return judged.Value - price;
    }
}

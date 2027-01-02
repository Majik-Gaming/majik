using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>"Sacrifice this: You gain life equal to ..." is used once, so never for nothing (CR 119.10), and for a permanent
/// that stays only when the life is worth more than it. Life lost this turn still grows while damage can come and starts at
/// zero again in the next turn (CR 119.3): that gain waits for the damage unless it is what the bot survives it with. Then it is
/// taken for half the permanent's worth at a low life total, and above one for more than twice its worth.</summary>
internal sealed class CountedLifeForItselfActivation() : ActivationCheck(231, 131)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility
            {
                Source: Permanent source,
                Definition: ActivatedAbilityDef { Effect: EffectDef.GainLife { Who: null or Drawers.You, Amount: not QuantityDef.Fixed and var amount } } frame,
            } || !frame.Costs.Any(static cost => cost is CostDef.SacrificeSelf)
            || AmountForecast.For(amount, self, source: source) is not { } life) return true;
        var gain = LifeGainRiderPolicy.Worth(self, self, Math.Max(0, life));
        if (gain <= 0) return false;
        var price = SacrificeTradePolicy.CostOfGivingUp(source);
        if (price <= 0) return true;
        var low = LifeLossRule.IsLow(self);
        if (amount is not QuantityDef.TurnCount) return low && gain > price;

        if (ChosenSourceShieldWorth.LifeAvertsLoss(game, self, gain)) return true;
        return !game.CombatStillAhead && game.Combat is not { CombatDamageDealt: false } && (low ? 2 * gain >= price : gain > 2 * price);
    }
}

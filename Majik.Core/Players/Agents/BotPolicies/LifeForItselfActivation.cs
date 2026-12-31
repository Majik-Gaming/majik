using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>"Sacrifice this: You gain N life" gives up a permanent that is leaving anyway, or, at a low life total, one worth
/// less than the life.</summary>
internal sealed class LifeForItselfActivation() : ActivationCheck(226)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility
            {
                Source: Permanent source,
                Definition: ActivatedAbilityDef
                {
                    Effect: EffectDef.GainLife { Who: null or Drawers.You, Amount: QuantityDef.Fixed life },
                } frame,
            } || !frame.Costs.Any(static cost => cost is CostDef.SacrificeSelf)) return true;
        var price = SacrificeTradePolicy.CostOfGivingUp(source);
        return price <= 0 || LifeLossRule.IsLow(self) && LifeGainRiderPolicy.Worth(self, self, life.Value) > price;
    }
}

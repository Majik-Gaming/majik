using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Keep a working mana source until it can be traded for cards without leaving the bot short of mana.</summary>
internal sealed class SacrificeManaForLoot() : ActivationCheck(250, 250)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility
            {
                Source: Permanent source,
                Definition: ActivatedAbilityDef { Effect: EffectDef.Instructions { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed draw }, EffectDef.Discard] },
                    Costs: [CostDef.TapSelf, CostDef.SacrificeSelf] },
            } || !source.Abilities.OfType<IManaAbility>().Any()) return true;

        if (!Primitives.Fx.MayChooseToDraw(self, draw.Value)) return false;
        return SacrificeSituation.IsDoomed(source) || self.Zones.Battlefield.CardsView.Count(card =>
            card != source && card.Abilities.OfType<IManaAbility>().Any()) >= 4;
    }
}

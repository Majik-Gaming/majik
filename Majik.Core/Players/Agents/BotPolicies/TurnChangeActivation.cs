using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class TurnChangeActivation() : ActivationCheck(150)
{
    internal override bool OffersCombatBoost(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.BecomeForm { SaysBaseSize: true, EndsThisTurn: true } } };

    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ability is ActivatedAbility { AnyPlayerMayActivate: true } || TurnChangePolicy.WorthActivating(ability, game);
}

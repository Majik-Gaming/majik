using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class ReturnToHandActivation() : ActivationCheck(110, 80)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ability is not ActivatedAbility returning
            || returning is { AnyPlayerMayActivate: true, Definition: Definitions.ActivatedAbilityDef { Effect: Definitions.EffectDef.ReturnSelfToOwnersHand } }
            || ReturnToHandActivationPolicy.WorthActivating(returning, self, game);
}

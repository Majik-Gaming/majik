using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class TargetedDamageActivation() : ActivationCheck(220, 120)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => TargetedDamageActivationPolicy.WorthActivating(ability, game);
}

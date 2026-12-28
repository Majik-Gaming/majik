using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class TargetedRemovalActivation() : ActivationCheck(200, 110)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => TargetedRemovalActivationPolicy.WorthActivating(ability, game);
}

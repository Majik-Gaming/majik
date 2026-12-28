using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class CopyUntilCleanupActivation() : ActivationCheck(180)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => CopyActivationPolicy.WorthActivating(ability, game);
}

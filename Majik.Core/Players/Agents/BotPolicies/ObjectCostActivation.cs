using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class ObjectCostActivation() : ActivationCheck(130, 50)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ObjectCostActivationPolicy.WorthActivating(ability, self, game);
}

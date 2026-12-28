using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class GroupRemovalActivation() : ActivationCheck(190)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => GroupRemovalPolicy.WorthActivating(ability, game);
}

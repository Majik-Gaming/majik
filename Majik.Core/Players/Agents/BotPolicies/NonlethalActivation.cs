using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class NonlethalActivation() : ActivationCheck(210)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => !LifeLossRule.Refuses(game, self, new PriorityAction.ActivateAbility(ability, []));
}

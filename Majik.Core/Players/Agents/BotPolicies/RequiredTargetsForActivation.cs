using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class RequiredTargetsForActivation() : ActivationCheck(240, 140)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => RequiredTargetsPolicy.WorthActivating(ability, game);
}

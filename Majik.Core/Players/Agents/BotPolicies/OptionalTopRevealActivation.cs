using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class OptionalTopRevealActivation() : ActivationCheck(25, 165)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => OptionalTopRevealPolicy.WorthActivating(ability, game);
}

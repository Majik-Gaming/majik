using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class GraveyardReturnActivation() : ActivationCheck(230, 130)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => GraveyardReturnPolicy.Gain(ability, game) is not <= 0;
}

using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class ExiledCastActivation() : ActivationCheck(50)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ExiledCastActivationPolicy.Worth(ability, game) is not false;
}

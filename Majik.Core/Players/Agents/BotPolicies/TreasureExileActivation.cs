using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class TreasureExileActivation() : ActivationCheck(60, 180)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => TreasureExileActivationPolicy.Worth(ability, game) is not false;
}

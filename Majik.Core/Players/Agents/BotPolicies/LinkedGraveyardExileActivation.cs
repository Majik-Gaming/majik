using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class LinkedGraveyardExileActivation() : ActivationCheck(40, 170)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => LinkedGraveyardExilePolicy.Worth(ability, game) is not false;
}

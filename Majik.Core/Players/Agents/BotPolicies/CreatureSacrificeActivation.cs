using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class CreatureSacrificeActivation() : ActivationCheck(140)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => CreatureSacrificeActivationPolicy.WorthActivating(ability, self, game.AllPlayers) != false;
}

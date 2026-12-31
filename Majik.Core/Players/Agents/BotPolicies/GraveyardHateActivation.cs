using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class GraveyardHateActivation() : ActivationCheck(45, 190)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => GraveyardHateActivationPolicy.WorthActivating(ability, self, game);
}

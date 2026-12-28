using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class LibraryActivation() : ActivationCheck(10, 150)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => LibraryActivationPolicy.WorthActivating(ability, self);
}

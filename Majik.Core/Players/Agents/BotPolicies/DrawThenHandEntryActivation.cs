using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class DrawThenHandEntryActivation() : ActivationCheck(30)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => DrawThenHandEntryActivationPolicy.Worth(ability, game) is not false;
}

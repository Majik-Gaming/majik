using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HandRedrawActivation() : ActivationCheck(170, 70)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => HandRedrawPolicy.WorthActivating(ability, game);
}

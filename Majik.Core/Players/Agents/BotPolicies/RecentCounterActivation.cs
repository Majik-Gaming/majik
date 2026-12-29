using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class RecentCounterActivation() : ActivationCheck(105, 15)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => RecentCounterActivationPolicy.WorthActivating(ability, game);
}

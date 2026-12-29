using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class LifeGainProhibitionActivation() : ActivationCheck(155)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        LifeGainRiderPolicy.GainPreventedBy(ability, game) is not <= 0;
}

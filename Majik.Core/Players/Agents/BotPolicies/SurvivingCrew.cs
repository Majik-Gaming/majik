using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class SurvivingCrew() : ActivationCheck(215, 115)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) => !EntrySizePolicy.DiesOfItsCrew(ability);
}

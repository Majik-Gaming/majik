using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class SurvivingActivationTargets() : ActivationCheck(90, 200)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ability is not ActivatedAbility sacrificing || TargetPoolDefaults.HasTargetSurvivingCosts(sacrificing, game);
}

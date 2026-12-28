using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class LegalTargetsForActivation() : ActivationCheck(80)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ability is not ActivatedAbility targeted
            || Targeting.TargetFeasibility.HasLegalTargets(targeted.TargetRequests, game, targeted.Source);
}

using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class PhaseOutActivation() : ActivationCheck(120, 90)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ability is not ActivatedAbility phasing || PhaseOutPolicy.WorthActivating(phasing, game);
}

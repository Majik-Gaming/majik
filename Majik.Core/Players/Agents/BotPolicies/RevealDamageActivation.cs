using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class RevealDamageActivation() : ActivationCheck(20, 160)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => RevealDamageActivationPolicy.Worth(ability, game) is not false;
}

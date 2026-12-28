using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class NonEmptyActivation() : ActivationCheck(100, 10)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ability is not ActivatedAbility activated || activated.WouldChangeAnythingNow(game);
}

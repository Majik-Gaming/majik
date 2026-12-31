using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class SharedInstructionActivation() : ActivationCheck(225, 125)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        GroupDamageActivation.Judges(ability) || InstructionWorth.ActivationGain(ability, game) is null or > 0;
}

using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Bot.BotPolicies;

internal sealed class LibrarySafetyActivation() : ActivationCheck(0, 60)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => TopSelection.Allows(game, ability) && !DrawRule.RefusesActivation(game, self, ability)
            && (ability is not ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.Mill } }
                || InstructionWorth.ActivationGain(ability, game) is null or > 0);
}

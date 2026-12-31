using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class YourFirstMainPhaseEventGame : TriggerEventGame
{
    internal override string Id => "your-first-main-phase";
    internal override IReadOnlyList<string> Heads => [ExileGraveyardCardBranchInstructionGame.Head];

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is ExileGraveyardCardBranchInstructionGame or ExileGraveyardByTypeInstructionGame
                or OptionalTopRevealLifeLossInstructionGame or SearchInstructionGame or LookAndTakeInstructionGame or LookAssignmentsInstructionGame or AddManaInstructionGame
            || then is JoinedInstructionGame joined && joined.UsesOnlyController(words) ? null
            : "CR 505.1a: the graveyard-card branch, optional top-card reveal, look at the top cards, search and added mana are paired with this phase.";

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        YourStepEventGame.AtStep(game, you, StepStateType.PreCombatMain, watch);
}

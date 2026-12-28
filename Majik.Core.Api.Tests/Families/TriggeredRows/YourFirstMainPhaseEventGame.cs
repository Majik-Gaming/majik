using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class YourFirstMainPhaseEventGame : TriggerEventGame
{
    internal override string Id => "your-first-main-phase";
    internal override IReadOnlyList<string> Heads => [ExileGraveyardCardBranchInstructionGame.Head];

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is ExileGraveyardCardBranchInstructionGame ? null
            : "CR 505.1a: only the graveyard-card branch is paired with this phase in these games.";

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        YourStepEventGame.AtStep(game, you, StepStateType.PreCombatMain, watch);
}

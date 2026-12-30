using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class YourSecondMainPhaseEventGame : TriggerEventGame
{
    internal override string Id => "your-second-main-phase";
    internal override IReadOnlyList<string> Heads => ["At the beginning of your second main phase"];

    internal override bool LimitsControllerOnlyInstructions => true;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is SearchInstructionGame && words.Contains("into your graveyard", StringComparison.Ordinal)
            ? null : "Only the search into the graveyard has a proof at this phase.";

    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        YourStepEventGame.AtStep(game, you, StepStateType.PostCombatMain, watch);
}

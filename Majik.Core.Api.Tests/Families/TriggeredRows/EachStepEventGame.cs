using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class EachStepEventGame : TriggerEventGame
{
    internal const string Upkeep = "At the beginning of each upkeep";
    internal const string Combat = "At the beginning of each combat";

    internal override string Id => "each-step";
    internal override IReadOnlyList<string> Heads => [Upkeep, Combat];
    internal override bool NamesPlayer(string head) => true;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        then is ShareKeywordsInstructionGame or ThatPlayerDrawInstructionGame or OptionalTopRevealLifeLossInstructionGame or SearchInstructionGame
            || words == SourceCountersInstructionGame.Active
            ? null : "This event proves keyword sharing, the controller's top-card reveal and search, and counts and draws for the player beginning the step.";

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var step = head == Upkeep ? StepStateType.Upkeep : StepStateType.BeginningOfCombat;
        var active = game.Players.Last(player => player != you);
        game.SetTurn(active);
        Action<int>? after = null;
        var looked = false;
        game.Script(active).QueuePriorityAt(step, _ =>
        {
            after = watch();
            return PriorityAction.Pass;
        });
        game.Script(active).QueuePriorityAt(step, _ =>
        {
            after!(1);
            looked = true;
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(step);
        Assert.True(looked);
    }
}

using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class YourStepEventGame : TriggerEventGame
{
    internal override string Id => "your-step";

    internal override IReadOnlyList<string> Heads =>
        ["At the beginning of your upkeep", "At the beginning of your end step", "At the beginning of combat on your turn"];

    // The same step of an opponent's turn comes first: the ability does not trigger in it (CR 603.2).
    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var step = head.EndsWith("upkeep", StringComparison.Ordinal) ? StepStateType.Upkeep
            : head.EndsWith("end step", StringComparison.Ordinal) ? StepStateType.End
            : StepStateType.BeginningOfCombat;
        return AtStep(game, you, step, watch);
    }

    internal static async Task AtStep(TestGame game, Player you, StepStateType step, Func<Action<int>> watch,
        Action? beforeOwnStep = null)
    {
        game.SetTurn(game.Players.Last(seat => seat != you));
        await game.BeginStepAsync(step);
        Assert.Equal(0, game.Services.Stack.Count);
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        game.SetTurn(you);
        beforeOwnStep?.Invoke();
        Action<int>? happened = null;
        var looked = false;
        game.Script(you).QueuePriorityAt(step, _ =>
        {
            happened = watch();
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(step, _ =>
        {
            happened!(1);
            looked = true;
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(step);

        Assert.True(looked, "priority comes back once the ability has resolved");
    }
}

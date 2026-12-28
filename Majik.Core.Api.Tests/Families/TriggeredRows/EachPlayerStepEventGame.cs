using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class EachPlayerStepEventGame : TriggerEventGame
{
    internal const string Draw = "At the beginning of each player's draw step";
    internal const string End = "At the beginning of each player's end step";

    internal override string Id => "each-player-step";
    internal override IReadOnlyList<string> Heads => [Draw, End];
    internal override bool NamesPlayer(string head) => true;

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var step = head == Draw ? StepStateType.Draw : StepStateType.End;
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

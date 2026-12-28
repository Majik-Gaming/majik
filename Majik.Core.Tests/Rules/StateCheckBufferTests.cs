using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

public sealed class StateCheckBufferTests
{
    [Fact]
    public async Task AWaitingCheckKeepsItsTurnOrderDuringAnotherCheckAndAFork()
    {
        using var live = new TestGame(carol: new(), dave: new());
        live.SetTurn(live.Bob);
        var legend = live.Place(live.Alice, "Isamaru, Hound of Konda");
        var otherLegend = live.Place(live.Alice, "Isamaru, Hound of Konda");
        live.Place(live.Carol, "Hill Giant");
        var agent = new WaitingAgent();
        live.SetAgent(live.Alice, agent);
        var services = live.Services;
        Player? replacementSeat = null;

        var waiting = services.StateBasedActions.CheckStateBasedActionsAsync(live.Players).AsTask();
        try
        {
            await agent.Asked.Task.WaitAsync(HangGuard.Bound);
            Assert.False(waiting.IsCompleted);
            var fork = SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: services.Stack, liveTurnState: services.TurnState);
            var forkAlice = fork.State.PlayerFor(live.Alice);
            fork.Driver.SetPosition(fork.State.PlayerFor(live.Bob), 1, StepStateType.PreCombatMain);
            using (fork.Driver.Open())
                Assert.True(await fork.Game.Services.StateBasedActions.CheckStateBasedActionsAsync(fork.Game.Players));
            Assert.Single(forkAlice.Zones.Battlefield.CardsView);
            Assert.Equal(2, live.Alice.Zones.Battlefield.CardsView.Count);

            // CR 101.4: after Alice answers, the replacement for the legend move
            // still reads the outer check from Bob's seat.
            services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, otherLegend) && move.ToZone == ZoneType.Graveyard,
                static (move, _) => move with { ToZone = ZoneType.Exile },
                (move, _, ctx) =>
                {
                    replacementSeat = ctx.Controller;
                    return new ValueTask<ZoneMoveIntent?>(move with { ToZone = ZoneType.Exile });
                }));
            Assert.False(await services.StateBasedActions.CheckStateBasedActionsAsync([live.Carol, live.Players[3]]));
        }
        finally
        {
            agent.Answer.TrySetResult([legend]);
            await waiting.WaitAsync(HangGuard.Bound);
        }

        Assert.Same(live.Bob, replacementSeat);
        Assert.Equal(ZoneType.Battlefield, legend.Zone);
        Assert.Equal(ZoneType.Exile, otherLegend.Zone);
    }

    private sealed class WaitingAgent : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<IReadOnlyList<object>> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext ctx, ChoiceRequest request, CancellationToken ct)
        {
            Asked.SetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }
}

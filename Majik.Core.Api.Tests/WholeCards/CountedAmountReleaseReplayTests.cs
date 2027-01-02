using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class CountedAmountReleaseReplayTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task UnionCountsTheNewHandInLivePlayAForkAndAReplay(int seats)
    {
        const int seed = 611;
        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Union of the Third Path", "Think Twice"],
                Battlefield: ["Plains", "Plains", "Plains", "Island", "Island"]);
            var table = seats == 2 ? LiveTable.Create(alice, new Seat())
                : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var union = table.In(table.Alice, ZoneType.Hand, "Union of the Third Path");
        var response = table.In(table.Alice, ZoneType.Hand, "Think Twice");
        GameSnapshot? snapshot = null;
        SandboxGame? fork = null;
        string? after = null;
        var handBeforeDraws = 0;
        table.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (snapshot is null && live.LiveStack.Count == 2 && union.Zone == ZoneType.Stack && response.Zone == ZoneType.Stack)
            {
                snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
                fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                    liveStack: live.LiveStack, liveTurnState: live.Game.Services.TurnState);
                handBeforeDraws = live.Alice.Zones.Hand.Count;
            }
            if (snapshot is not null && after is null && union.Zone == ZoneType.Graveyard)
            {
                Assert.Equal(20 + handBeforeDraws + 2, live.Alice.LifeTotal);
                after = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
            }
        };

        await table.RunAsync(prompt =>
        {
            var castable = prompt.LegalActions?.CastableCardIds;
            if (table.IsMain && castable?.Contains(union.InstanceId) == true) return LiveTable.Cast(union);
            return union.Zone == ZoneType.Stack && castable?.Contains(response.InstanceId) == true
                ? LiveTable.Cast(response) : null;
        });
        Assert.Empty(table.Problems);
        Assert.NotNull(snapshot);
        Assert.NotNull(fork);
        Assert.NotNull(after);

        fork.Driver.SetPosition(fork.Game.Players[0], 1, StepStateType.PreCombatMain);
        using (fork.Driver.Open())
            await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        Assert.Equal(after, StateFingerprint.Of(fork.Game.Players, fork.Game.Services.Stack, 0));

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        while (!replay.LiveStack.IsEmpty)
        {
            var holder = Assert.Single(replay.Seats, seat => replay.RemoteAgentOf(seat.Id).HasPending);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = holder.Id }).WaitAsync(HangGuard.Bound);
        }
        Assert.Equal(after, StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
    }
}

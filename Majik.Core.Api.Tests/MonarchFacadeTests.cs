using System.Text.RegularExpressions;
using Majik.Core.Events;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class MonarchFacadeTests
{
    [Fact]
    public async Task BeforeAnyTurnSuccessionStartsAfterTheLeavingMonarch()
    {
        using var table = CrownedTable();
        var game = table.Game;
        var dave = table.Seats[3];
        var changes = new List<MonarchChangedEvent>();
        table.EventBus.Subscribe<MonarchChangedEvent>(changes.Add);

        await table.ConcedeAsync(dave.Id);

        Assert.Equal(0, game.TurnNumber);
        Assert.True(dave.HasLost);
        Assert.Same(table.Alice, game.Monarch);
        Assert.Same(table.Alice, Assert.Single(changes).NewMonarch);
    }

    [Fact]
    public async Task PreTurnDeparturesReplayTheSameSuccession()
    {
        using var table = CrownedTable();
        foreach (var seat in new[] { 3, 1, 2, 4 })
            await table.ConcedeAsync(table.Seats[seat].Id);

        var replayedChanges = new List<MonarchChangedEvent>();
        using var replay = await GameFacade.FromSnapshot(table.SaveSnapshot(), CrownedTable,
            facade => facade.EventBus.Subscribe<MonarchChangedEvent>(replayedChanges.Add)).WaitAsync(HangGuard.Bound);

        Assert.Same(replay.Alice, replay.Game.Monarch);
        Assert.Same(replay.Alice, (await replay.FullGameTask!).Winner);
        Assert.Same(replay.Alice, Assert.Single(replayedChanges).NewMonarch);
        Assert.Equal(Position(table), Position(replay));
    }

    [Fact]
    public void MonarchChangesStayOnTheEngineBus()
    {
        using var table = GameFacade.Create(FacadeSeats.Table(2));
        var engineChanges = new List<MonarchChangedEvent>();
        var wireTypes = new List<string>();
        table.EventBus.Subscribe<MonarchChangedEvent>(engineChanges.Add);
        using var subscriber = table.Subscribe(e => wireTypes.Add(e.Type));

        Assert.Null(table.GetState().MonarchPlayerId);
        Assert.All(table.Seats, seat => Assert.Null(table.GetStateFor(seat.Id)!.MonarchPlayerId));
        Assert.True(table.Game.BecomeMonarch(table.Seats[1]));

        Assert.Single(engineChanges);
        Assert.DoesNotContain(nameof(MonarchChangedEvent), wireTypes);
        Assert.Equal(table.Bob.Id, table.GetState().MonarchPlayerId);
        Assert.All(table.Seats, seat => Assert.Equal(table.Bob.Id, table.GetStateFor(seat.Id)!.MonarchPlayerId));
    }

    private static GameFacade CrownedTable()
    {
        var table = GameFacade.Create(FacadeSeats.Table(5));
        table.Game.BecomeMonarch(table.Seats[3]);
        table.Game.PreventBecomingMonarchThisTurn(table.Seats[4]);
        return table;
    }

    private static string Position(GameFacade table) =>
        Regex.Replace(StateFingerprint.Of(table.Seats, table.LiveStack, table.Triggers.PendingCount), "#[a-f0-9]{6}", "");
}

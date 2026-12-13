using Majik.Core.Events;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class MonarchFacadeTests
{
    [Fact]
    public async Task BeforeAnyTurnSuccessionStartsAfterTheLeavingMonarch()
    {
        using var table = GameFacade.Create(FacadeSeats.Table(5));
        var game = table.Game;
        var dave = table.Seats[3];
        game.BecomeMonarch(dave);
        game.PreventBecomingMonarchThisTurn(table.Seats[4]);
        var changes = new List<MonarchChangedEvent>();
        table.EventBus.Subscribe<MonarchChangedEvent>(changes.Add);

        await table.ConcedeAsync(dave.Id);

        Assert.Equal(0, game.TurnNumber);
        Assert.True(dave.HasLost);
        Assert.Same(table.Alice, game.Monarch);
        Assert.Same(table.Alice, Assert.Single(changes).NewMonarch);
    }

    [Fact]
    public void MonarchChangesStayOnTheEngineBus()
    {
        using var table = GameFacade.Create(FacadeSeats.Table(2));
        var engineChanges = new List<MonarchChangedEvent>();
        var wireTypes = new List<string>();
        table.EventBus.Subscribe<MonarchChangedEvent>(engineChanges.Add);
        using var subscriber = table.Subscribe(e => wireTypes.Add(e.Type));

        Assert.True(table.Game.BecomeMonarch(table.Seats[1]));

        Assert.Single(engineChanges);
        Assert.DoesNotContain(nameof(MonarchChangedEvent), wireTypes);
    }
}

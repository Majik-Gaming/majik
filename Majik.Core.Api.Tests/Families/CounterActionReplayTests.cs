using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class CounterActionReplayTests
{
    [Fact]
    public async Task AReplayResolvesTheSavedBolsterTrigger()
    {
        static LiveTable Build() => LiveTable.Create(
            new Seat(Hand: ["Doom Blade"],
                Battlefield: ["Swamp", "Swamp", "Abzan Skycaptain", "Grizzly Bears", "Hill Giant"]),
            new Seat(), new Seat());

        var table = Build();
        var removal = table.In(table.Alice, ZoneType.Hand, "Doom Blade");
        var captain = table.In(table.Alice, ZoneType.Battlefield, "Abzan Skycaptain");
        table.TargetAnswer = _ => new ChooseTargetsCommand([captain.InstanceId]);
        GameSnapshot? saved = null;
        table.CancelPrompt = _ =>
        {
            if (saved is null && captain.Zone == ZoneType.Graveyard && table.Facade.LiveStack.Count == 1)
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(table.Facade.SaveSnapshot()));
            return false;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(removal)));

        Assert.Empty(table.Problems);
        Assert.Equal((2, 0), Counters(table.Facade));
        Assert.NotNull(saved);
        using var replay = await GameFacade.FromSnapshot(saved, () => Build().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(1, replay.LiveStack.Count);
        Assert.Equal((0, 0), Counters(replay));
        while (replay.LiveStack.Count > 0)
        {
            var seat = replay.Seats.First(player => replay.RemoteAgentOf(player.Id).HasPending);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        }
        Assert.Equal(Counters(table.Facade), Counters(replay));
    }

    private static (int Bears, int Giant) Counters(GameFacade game) =>
        (ReadCounter(game, "Grizzly Bears"), ReadCounter(game, "Hill Giant"));

    private static int ReadCounter(GameFacade game, string name) =>
        ((Permanent)game.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == name))
        .Counters.Count(CounterType.PlusOnePlusOne);
}

using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 603.3, 603.10a: a game saved while a "leaves the battlefield" firing waits on the stack is replayed to the
/// same firing, which resolves in the copy as it does in the game.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class WatchedDepartureReplayTests
{
    private static LiveTable Build() => LiveTable.Create(
        new Seat(Hand: ["Unsummon"], Battlefield: ["Island", "Ninth Bridge Patrol", "Grizzly Bears"]),
        new Seat(), new Seat());

    private static int Counters(GameFacade game) => ((Permanent)game.Alice.Zones.Battlefield.GetCards()
        .Single(c => c.Name == "Ninth Bridge Patrol")).Counters.Count(CounterType.PlusOnePlusOne);

    [Fact]
    public async Task ASaveAtTheTriggerReplaysIt()
    {
        var table = Build();
        var spell = table.In(table.Alice, ZoneType.Hand, "Unsummon");
        var bear = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        table.TargetAnswer = _ => new ChooseTargetsCommand([bear.InstanceId]);
        GameSnapshot? saved = null;
        table.CancelPrompt = _ =>
        {
            if (saved is null && bear.Zone == ZoneType.Hand && table.Facade.LiveStack.Count == 1)
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(table.Facade.SaveSnapshot()));
            return false;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull("the trigger waited on the stack at a priority");
        Counters(table.Facade).Should().Be(1);
        using var copy = await GameFacade.FromSnapshot(saved!, () => Build().Facade).WaitAsync(HangGuard.Bound);
        copy.LiveStack.Count.Should().Be(1);
        Counters(copy).Should().Be(0);
        while (copy.LiveStack.Count > 0)
        {
            var seat = copy.Seats.First(p => copy.RemoteAgentOf(p.Id).HasPending);
            await copy.SubmitAsync(new PassPriorityCommand { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        }

        Counters(copy).Should().Be(1);
    }
}

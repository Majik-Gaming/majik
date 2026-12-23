using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 603.3: a game saved while an "enters" firing of the watched events waits on the stack is replayed to the same
/// firing, which resolves in the copy as it does in the game.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class WatchedEntryReplayTests
{
    private static LiveTable Build(int seats)
    {
        var first = new Seat(Hand: ["Sol Ring"], Battlefield: ["Island", "Reckless Fireweaver"]);
        return seats switch
        {
            2 => LiveTable.Create(first, new Seat()),
            3 => LiveTable.Create(first, new Seat(), new Seat()),
            _ => LiveTable.Create(first, new Seat(), new Seat(), new Seat()),
        };
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ASaveAtTheTriggerReplaysIt(int seats)
    {
        var table = Build(seats);
        var spell = table.In(table.Alice, ZoneType.Hand, "Sol Ring");
        GameSnapshot? saved = null;
        table.CancelPrompt = _ =>
        {
            if (saved is null && spell.Zone == ZoneType.Battlefield && table.Facade.LiveStack.Count == 1)
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(table.Facade.SaveSnapshot()));
            return false;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        table.Problems.Should().BeEmpty();
        saved.Should().NotBeNull("the trigger waited on the stack at a priority");
        using var copy = await GameFacade.FromSnapshot(saved!, () => Build(seats).Facade).WaitAsync(HangGuard.Bound);
        copy.LiveStack.Count.Should().Be(1);
        while (copy.LiveStack.Count > 0)
        {
            var seat = copy.Seats.First(p => copy.RemoteAgentOf(p.Id).HasPending);
            await copy.SubmitAsync(new PassPriorityCommand { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        }

        copy.Seats.Select(p => p.LifeTotal).Should().Equal(table.Facade.Seats.Select(p => p.LifeTotal));
        copy.Seats.Skip(1).Should().OnlyContain(p => p.LifeTotal == 19);
    }
}

using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class ConniveIdentityReplayTests
{
    private static LiveTable Build() => LiveTable.Create(
        new Seat(Hand: ["Fog", "Fog", "Cloudshift", "Grizzly Bears"],
            Battlefield: ["Forest", "Forest", "Plains", "Ledger Shredder"]),
        new Seat(), new Seat());

    private static Permanent Shredder(GameFacade game) =>
        (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == "Ledger Shredder");

    [Fact]
    public async Task RestoringAfterTheBlinkDoesNotRetargetTheOldTrigger()
    {
        var table = Build();
        var shredder = Shredder(table.Facade);
        var original = shredder.Ref;
        var fogs = table.Alice.Zones.Hand.CardsView.Where(c => c.Name == "Fog").ToArray();
        var blink = table.In(table.Alice, ZoneType.Hand, "Cloudshift");
        table.PreferTargets.Add(shredder.InstanceId);
        table.PreferNames.Add("Grizzly Bears");
        GameSnapshot? saved = null;
        table.CancelPrompt = _ =>
        {
            if (saved is null && shredder.Ref != original && shredder.Zone == ZoneType.Battlefield && table.StackCount == 2)
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(table.Facade.SaveSnapshot()));
            return false;
        };
        var cast = table.InMain(() => LiveTable.Cast(fogs[0]), () => LiveTable.Cast(fogs[1]));
        await table.RunAsync(prompt => table.StackCount == 2 && blink.Zone == ZoneType.Hand
            ? LiveTable.Cast(blink) : cast(prompt));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Check(table.Facade);

        using var copy = await GameFacade.FromSnapshot(saved, () => Build().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(2, copy.LiveStack.Count);
        var discarded = false;
        while (copy.LiveStack.Count > 0)
        {
            var seat = copy.Seats.First(p => copy.RemoteAgentOf(p.Id).HasPending);
            var pending = copy.RemoteAgentOf(seat.Id).PendingPayload!;
            if (pending.ChoiceView is { } view)
            {
                Assert.Same(copy.Alice, seat);
                var pick = pending.Candidates!.Single(c => c.Name == "Grizzly Bears");
                await copy.SubmitAsync(new ChoiceCommand(view.Kind, [pick.InstanceId]) { PlayerId = seat.Id })
                    .WaitAsync(HangGuard.Bound);
                discarded = true;
            }
            else
            {
                await copy.SubmitAsync(new PassPriorityCommand { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
            }
        }
        Assert.True(discarded);
        Check(copy);

        static void Check(GameFacade game)
        {
            Assert.Contains(game.Alice.Zones.Graveyard.CardsView, c => c.Name == "Grizzly Bears");
            Assert.Equal(0, Shredder(game).Counters.Count(CounterType.PlusOnePlusOne));
        }
    }
}

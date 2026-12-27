using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BorrowCreatureReplayTests
{
    [Fact]
    public async Task AGameSavedWhileACreatureIsBorrowedReplaysWithTheSameControllerAndHaste()
    {
        static LiveTable Position()
        {
            var table = LiveTable.Create(
                new Seat(Hand: ["Act of Treason"], Battlefield: ["Mountain", "Mountain", "Mountain"]),
                new Seat(Battlefield: ["Hill Giant"]));
            table.KeepOpeningHands = true;
            return table;
        }

        var table = Position();
        using var game = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, "Act of Treason");
        var target = table.In(table.Bob, ZoneType.Battlefield, "Hill Giant");
        table.PreferTargets.Add(target.InstanceId);
        GameSnapshot? snapshot = null;
        table.Observe = prompt =>
        {
            if (spell.Zone == ZoneType.Graveyard && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && target.Controller == table.Alice) snapshot ??= game.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));
        table.Problems.Should().BeEmpty();
        snapshot.Should().NotBeNull();

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var borrowed = replay.Seats[0].Zones.Battlefield.CardsView.OfType<Permanent>().Single(p => p.Name == "Hill Giant");
        borrowed.Controller.Should().BeSameAs(replay.Seats[0]);
        borrowed.Owner.Should().BeSameAs(replay.Seats[1]);
        borrowed.HasEffectiveKeyword("Haste").Should().BeTrue();
        borrowed.IsTapped.Should().BeFalse();
    }
}

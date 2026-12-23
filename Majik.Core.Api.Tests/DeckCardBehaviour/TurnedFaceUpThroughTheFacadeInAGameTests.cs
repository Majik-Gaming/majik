using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// CR 708.8 — what the client sees of a manifested creature turned face up: its controller keeps one id
/// throughout, every other seat learns the card only then, and a game rebuilt from a save made while an
/// until-end-of-turn pump is on it shows the same, at two and four seats.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TurnedFaceUpThroughTheFacadeInAGameTests
{
    private static LiveTable Position(int seats)
    {
        // The library is Hill Giants and nothing else, so whichever the opening draw leaves on top is manifested.
        var alice = new Seat(
            Hand: ["Reality Shift", "Giant Growth"],
            Battlefield: ["Island", "Island", "Forest", "Mountain", "Mountain", "Mountain", "Mountain", "Innocuous Rat"],
            Library: Enumerable.Repeat("Hill Giant", 12).ToArray(), Wastes: 0);
        return seats == 4
            ? LiveTable.Create(alice, new Seat(), new Seat(), new Seat())
            : LiveTable.Create(alice, new Seat());
    }

    private static CardSnapshotDto FaceDownOrGiant(GameFacade facade, Guid viewer) =>
        facade.GetStateFor(viewer)!.Players.Single(p => p.Id == facade.Alice.Id).Battlefield.Cards
            .Single(c => c.Power is not null && c.Name != "Innocuous Rat");

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThePumpStays_TheControllersIdStays_AndASaveShowsTheSame(int seats)
    {
        var t = Position(seats);
        using var facade = t.Facade;
        GameSnapshot? down = null, up = null;
        CardSnapshotDto? mineDown = null, theirsDown = null, mineUp = null, theirsUp = null;

        await t.RunAsync(t.InMain(
            () =>
            {
                t.PreferTargets.Insert(0, t.In(t.Alice, ZoneType.Battlefield, "Innocuous Rat").InstanceId);
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Reality Shift"));
            },
            () =>
            {
                var faceDown = facade.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsFaceDown);
                t.PreferTargets.Insert(0, faceDown.InstanceId);
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Giant Growth"));
            },
            () =>
            {
                mineDown = FaceDownOrGiant(facade, facade.Alice.Id);
                theirsDown = FaceDownOrGiant(facade, facade.Bob.Id);
                down = facade.SaveSnapshot();
                return t.TurnFaceUp(facade.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsFaceDown));
            },
            () =>
            {
                mineUp = FaceDownOrGiant(facade, facade.Alice.Id);
                theirsUp = FaceDownOrGiant(facade, facade.Bob.Id);
                up = facade.SaveSnapshot();
                return null;
            }));

        t.Problems.Should().BeEmpty();
        (mineDown!.Power, mineDown.Toughness).Should().Be((5, 5));
        (mineUp!.Power, mineUp.Toughness, mineUp.Name).Should().Be((6, 6, "Hill Giant"));
        mineUp.InstanceId.Should().Be(mineDown.InstanceId);
        theirsDown!.InstanceId.Should().NotBe(mineDown.InstanceId);
        theirsDown.Name.Should().NotBe("Hill Giant");
        theirsUp!.InstanceId.Should().Be(mineDown.InstanceId);

        using var rebuiltDown = await GameFacade.FromSnapshot(Roundtrip(down!), () => Position(seats).Facade).WaitAsync(HangGuard.Bound);
        var again = FaceDownOrGiant(rebuiltDown, rebuiltDown.Alice.Id);
        (again.Power, again.Toughness).Should().Be((5, 5));
        using var rebuiltUp = await GameFacade.FromSnapshot(Roundtrip(up!), () => Position(seats).Facade).WaitAsync(HangGuard.Bound);
        var turned = FaceDownOrGiant(rebuiltUp, rebuiltUp.Alice.Id);
        (turned.Power, turned.Toughness, turned.Name).Should().Be((6, 6, "Hill Giant"));
    }

    private static GameSnapshot Roundtrip(GameSnapshot snapshot) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
}

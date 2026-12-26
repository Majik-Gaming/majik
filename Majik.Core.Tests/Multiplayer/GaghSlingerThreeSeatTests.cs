using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class GaghSlingerThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Gagh Slinger", 2, OpponentWordings.EachOpponent)]
    public async Task ACreatureOfBothTypesDamagesEachOpponentOnce()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Gagh Slinger");
        var worf = game.Place(game.Alice, "Worf, Chief Tactical Officer", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        (await game.CastAsync(game.Alice, worf)).Should().BeTrue();
        await game.ResolveAsync();

        worf.Zone.Should().Be(ZoneType.Battlefield);
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 19, 19);
    }
}

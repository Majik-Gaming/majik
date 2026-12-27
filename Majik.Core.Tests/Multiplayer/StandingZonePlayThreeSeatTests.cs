using Majik.Core.CardData;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class StandingZonePlayThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Verge Rangers", 3, OpponentWordings.AnOpponent)]
    public async Task EitherOpponentCanHaveMoreLandsThanVergeRangersController()
    {
        using var game = new TestGame(carol: new(), playersGame: true);
        var player = game.Alice;
        game.Place(player, "Verge Rangers");
        game.Place(player, "Forest");
        game.Place(game.Bob, "Island");
        game.Place(game.Carol, "Swamp");
        var top = game.Place(player, "Plains", ZoneType.Library);
        Assert.DoesNotContain(top, PlayPermissions.Lands(player, game.Players, player));

        var extra = game.Place(game.Carol, "Swamp");
        Assert.Contains(top, PlayPermissions.Lands(player, game.Players, player));
        game.Leave(extra, ZoneType.Graveyard);
        Assert.DoesNotContain(top, PlayPermissions.Lands(player, game.Players, player));

        game.Place(game.Bob, "Island");
        Assert.True(await game.ActAsync(player, new PriorityAction.PlayLand(top)));
        Assert.Equal(ZoneType.Battlefield, top.Zone);
    }
}

using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CommanderChoiceThreeSeatTests
{
    private const string Will = "Will of the Jeskai";

    [Fact]
    [ThreeSeatProof(Will, 1, OpponentWordings.EachPlayer, 1)]
    public async Task WillOfTheJeskai_RedrawsForAllThreeSeatsInTurnOrder()
    {
        using var game = new TestGame(carol: new());
        var active = game.Carol;
        var order = new[] { active, game.Alice, game.Bob };
        var discarded = order.Select(player => game.Place(player, "Island", ZoneType.Hand)).ToArray();
        foreach (var player in order)
        {
            for (var i = 0; i < 6; i++) game.Place(player, "Mountain", ZoneType.Library);
            game.Script(player).QueueYesNo(true);
        }

        var draws = game.Record<CardDrawnEvent>();
        var spell = game.Place(active, Will, ZoneType.Hand);
        game.SetTurn(active);
        game.AddMana(active, "CCCR");
        game.Script(active).QueueMode(0);
        Assert.True(await game.CastAsync(active, spell));
        await game.ResolveAsync();

        Assert.All(discarded, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.Equal(order.SelectMany(player => Enumerable.Repeat(player, 5)), draws.Select(draw => draw.Player));
        Assert.All(order, player => Assert.Equal(5, player.Zones.Hand.Count));
    }
}

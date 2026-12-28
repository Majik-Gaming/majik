using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class GraveyardReturnThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Second Sunrise", 1, OpponentWordings.EachPlayer)]
    public async Task EveryoneReturnsTheirOwnCardsInTheSameEvent()
    {
        using var game = new TestGame(carol: new());
        var land = game.Place(game.Alice, "Plains");
        var artifact = game.Place(game.Bob, "Mind Stone");
        var enchantment = game.Place(game.Carol, "Glorious Anthem");
        var creature = game.Place(game.Carol, "Hill Giant");
        var stale = game.Place(game.Carol, "Grizzly Bears", ZoneType.Graveyard);
        var planeswalker = game.Place(game.Alice, "Jace Beleren");
        var arrivals = new[] { land, artifact, enchantment, creature };
        foreach (var card in arrivals) game.Leave(card, ZoneType.Graveyard);
        game.Leave(planeswalker, ZoneType.Graveyard);
        var moves = game.Record<CardMovedEvent>();
        var spell = game.Place(game.Alice, "Second Sunrise", ZoneType.Hand);
        game.AddMana(game.Alice, "1WW");

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.All(arrivals, card =>
        {
            Assert.Equal(ZoneType.Battlefield, card.Zone);
            Assert.Same(card.Owner, card.Controller);
        });
        var returned = moves.Where(e => e.FromZone == ZoneType.Graveyard).ToArray();
        Assert.Equal(4, returned.Length);
        Assert.NotNull(Assert.Single(returned.Select(e => e.Simultaneous).Distinct()));
        Assert.Equal(ZoneType.Graveyard, stale.Zone);
        Assert.Equal(ZoneType.Graveyard, planeswalker.Zone);
    }
}

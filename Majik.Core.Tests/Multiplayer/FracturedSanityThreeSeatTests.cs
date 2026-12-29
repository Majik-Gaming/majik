using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Keywords;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class FracturedSanityThreeSeatTests
{
    // CR 806.1, 701.17a, 702.29a and 702.29c.
    [Fact]
    [ThreeSeatProof("Fractured Sanity", 1, OpponentWordings.EachOpponent)]
    [ThreeSeatProof("Fractured Sanity", 3, OpponentWordings.EachOpponent)]
    public async Task CastingAndCyclingEachMillBothOpponents()
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Wastes", 20).ToArray());
        using var game = new TestGame(seat, seat, seat);
        var spell = game.Place(game.Alice, "Fractured Sanity", ZoneType.Hand);
        var cyclingCard = game.Place(game.Alice, "Fractured Sanity", ZoneType.Hand);
        var decks = game.Players.Select(player => player.Zones.Library.GetCards().ToArray()).ToArray();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UUU");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(decks[0], game.Alice.Zones.Library.GetCards());
        Assert.Equal(decks[1].Skip(14), game.Bob.Zones.Library.GetCards());
        Assert.Equal(decks[2].Skip(14), game.Carol.Zones.Library.GetCards());

        var cycling = Assert.Single(cyclingCard.Abilities.OfType<ActivatedAbility>(),
            ability => ability.KeywordName == ZoneKeywords.Cycling);
        game.AddMana(game.Alice, "1U");
        Assert.True(await game.ActivateAsync(game.Alice, cycling));
        await game.ResolveAsync();

        Assert.Equal(decks[0].Skip(1), game.Alice.Zones.Library.GetCards());
        Assert.Equal(decks[1].Skip(18), game.Bob.Zones.Library.GetCards());
        Assert.Equal(decks[2].Skip(18), game.Carol.Zones.Library.GetCards());
    }
}

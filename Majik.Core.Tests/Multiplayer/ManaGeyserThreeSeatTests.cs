using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ManaGeyserThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Mana Geyser", 1, OpponentWordings.AnOpponent)]
    public async Task TheThirdSeatsManaIncludesTappedLandsOfBothOpponents()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Carol);
        ((Permanent)game.Place(game.Alice, "Mountain")).Tap();
        ((Permanent)game.Place(game.Bob, "Forest")).Tap();
        ((Permanent)game.Place(game.Bob, "Forest")).Tap();
        ((Permanent)game.Place(game.Carol, "Mountain")).Tap();
        game.Place(game.Bob, "Forest");
        var geyser = game.Place(game.Carol, "Mana Geyser", ZoneType.Hand);
        game.AddMana(game.Carol, "3RR");

        Assert.True(await game.CastAsync(game.Carol, geyser));
        await game.ResolveAsync();

        Assert.Equal(ManaCounts.Of(ManaCost.Parse("RRR")), game.Carol.ManaPool.Counts);
        Assert.True(game.Alice.ManaPool.IsEmpty);
        Assert.True(game.Bob.ManaPool.IsEmpty);
    }
}

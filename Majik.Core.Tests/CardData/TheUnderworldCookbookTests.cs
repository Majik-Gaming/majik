using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class TheUnderworldCookbookTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DiscardForFoodAndSacrificeToReturnTheChosenCreature(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var cookbook = (Permanent)game.Place(game.Alice, "The Underworld Cookbook");
        var abilities = cookbook.Abilities.OfType<ActivatedAbility>().ToArray();
        Assert.Equal(2, abilities.Length);
        Assert.False(await game.ActivateAsync(game.Alice, abilities[0]));

        var discard = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var top = game.Place(game.Alice, "Plains", ZoneType.Library);
        Assert.True(await game.ActivateAsync(game.Alice, abilities[0]));
        Assert.True(cookbook.IsTapped);
        Assert.Equal(ZoneType.Graveyard, discard.Zone);
        await game.ResolveAsync();
        Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == "Food Token");
        Assert.Equal(ZoneType.Library, top.Zone);

        cookbook.Untap();
        game.AddMana(game.Alice, "4");
        Assert.False(await game.ActivateAsync(game.Alice, abilities[1]));
        Assert.Equal(ZoneType.Battlefield, cookbook.Zone);
        var returned = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        Assert.True(await game.ActivateAsync(game.Alice, abilities[1], returned));
        Assert.Equal(ZoneType.Graveyard, cookbook.Zone);
        Assert.Equal(ZoneType.Graveyard, returned.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, returned.Zone);
    }
}

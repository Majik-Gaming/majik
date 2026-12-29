using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class LightningHelixTests
{
    [Fact]
    public async Task LightningHelix_TargetingControllersPlaneswalker_RemovesLoyalty_AndController_Gains3Life()
    {
        using var game = new TestGame();
        // Damage to a planeswalker removes that much loyalty (CR 120.3c, 306.7).
        var planeswalker = game.Place(game.Alice, new Planeswalker(
            "Chandra, Torch of Defiance", "{2}{R}{R}", startingLoyalty: 5,
            supertypes: [CardSupertype.Legendary], subtypes: [CardSubtype.Chandra]));
        var helix = game.Place(game.Alice, "Lightning Helix", ZoneType.Hand);
        var startingLife = game.Alice.LifeTotal;
        game.AddMana(game.Alice, "RW");

        (await game.CastAsync(game.Alice, helix, planeswalker)).Should().BeTrue();
        await game.ResolveAsync();

        planeswalker.Loyalty.Should().Be(5 - 3, "3 loyalty removed from the targeted planeswalker");
        game.Alice.LifeTotal.Should().Be(startingLife + 3, "controller gains 3 life");
    }
}

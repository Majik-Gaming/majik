using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "M")]
public class NoMoreLiesTests
{
    [Fact]
    public void Create_HasInstantShape_Multicolour_WU()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "No More Lies", ZoneType.Hand);

        spell.Name.Should().Be("No More Lies");
        spell.HasType(CardType.Instant).Should().BeTrue();
        CardColors.GetColors(spell).Should().Contain(new[] { ManaColor.White, ManaColor.Blue });
        spell.ManaCost.Should().Be("{W}{U}");
        spell.ManaCostValue.TotalValue.Should().Be(2);
    }

    // CR 118.12a, 701.6a. Only a spell this effect counters goes to exile.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoMoreLies_ExilesOnlyTheCounteredSpell(bool pay)
    {
        using var game = new TestGame();
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, bolt, game.Alice)).Should().BeTrue();
        var target = game.Services.Stack.Top!;
        var counter = game.Place(game.Alice, "No More Lies", ZoneType.Hand);
        game.AddMana(game.Alice, "WU");
        if (pay)
        {
            game.AddMana(game.Bob, "CCC");
            game.Script(game.Bob).QueueYesNo(true);
        }

        (await game.CastAsync(game.Alice, counter, target)).Should().BeTrue();
        await game.ResolveAsync();

        var destination = pay ? ZoneType.Graveyard : ZoneType.Exile;
        bolt.Zone.Should().Be(destination);
        game.Bob.Zones.GetZone(destination).GetCards().Should().Contain(bolt);
        game.Alice.LifeTotal.Should().Be(pay ? 17 : 20);
    }
}

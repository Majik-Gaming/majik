using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "R")]
public class StromkirkOccultistFactoryTests
{
    [Fact]
    public void PrintsAVampireHorrorWithTrample()
    {
        using var game = new TestGame();
        var creature = (Creature)game.Place(game.Alice, "Stromkirk Occultist");

        creature.ManaCost.Should().Be("{2}{R}");
        creature.HasSubtype(CardSubtype.Vampire).Should().BeTrue();
        creature.HasSubtype(CardSubtype.Horror).Should().BeTrue();
        creature.BasePower.Should().Be(3);
        creature.BaseToughness.Should().Be(2);
        CombatAbilities.HasTrample(creature).Should().BeTrue();
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task OnlyHittingAPlayerExilesTheTopOfTheLibrary(bool hitsPlayer, bool hasCard)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Stromkirk Occultist");
        var top = hasCard ? game.Place(game.Alice, "Lightning Bolt", ZoneType.Library) : null;
        var hit = hitsPlayer ? new CombatDamageDealtEvent(source, game.Bob, 3)
            : new CombatDamageDealtEvent(source, game.Place(game.Bob, "Grizzly Bears"), 3);

        game.Services.EventBus.Publish(hit);
        await game.ResolveAsync();

        Assert.True(game.Alice.IsInGame);
        if (top is null)
        {
            Assert.Empty(game.Alice.Zones.Exile.CardsView);
            return;
        }
        Assert.Equal(hitsPlayer ? ZoneType.Exile : ZoneType.Library, top.Zone);
        Assert.Same(hitsPlayer ? game.Alice : null, top.RuntimeExileCastAllowedCaster);
    }
}

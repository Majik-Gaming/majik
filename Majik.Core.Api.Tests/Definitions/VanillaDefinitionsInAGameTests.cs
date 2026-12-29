using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed class VanillaDefinitionsInAGameTests
{
    [Fact]
    public async Task HillGiantBuiltByNameIsTheCreatureThatResolves()
    {
        using var game = new TestGame();
        var giant = (Creature)NamedCardFactory.Create("Hill Giant", game.Alice);
        giant.Name.Should().Be("Hill Giant");
        giant.ManaCost.Should().Be("{3}{R}");
        giant.HasSubtype(CardSubtype.Giant).Should().BeTrue();
        giant.BasePower.Should().Be(3);
        giant.BaseToughness.Should().Be(3);
        game.Place(game.Alice, giant, ZoneType.Hand);
        game.AddMana(game.Alice, "3R");

        (await game.CastAsync(game.Alice, giant)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.Zones.Battlefield.GetCards().Should().Contain(giant);
    }

    [Fact]
    public async Task ATestCreatureKeepsItsOwnIdentityThroughCastingAndTargeting()
    {
        using var game = new TestGame();
        var bear = game.Place(game.Alice, new Creature("Grizzly Bears", "{1}{G}", 2, 2), ZoneType.Hand);
        await game.EnterAsync(game.Alice, "Glorious Anthem");
        game.AddMana(game.Alice, "1GG");
        (await game.CastAsync(game.Alice, bear)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.Zones.Battlefield.GetCards().Should().Contain(bear);

        using (game.Game.EnterScope()) bear.Counters.Add(CounterType.PlusOnePlusOne);
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        (await game.CastAsync(game.Alice, growth, bear)).Should().BeTrue();
        await game.ResolveAsync();
        bear.Power.Should().Be(7);
        bear.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }
}

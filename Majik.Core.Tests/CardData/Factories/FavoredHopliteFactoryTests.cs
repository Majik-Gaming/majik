using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "W")]
public class FavoredHopliteFactoryTests
{
    [Fact]
    public void FavoredHoplite_HasItsPrintedCharacteristics()
    {
        using var game = new TestGame();
        var card = (Creature)game.Game.CreateCard(game.Alice, "Favored Hoplite");

        card.ManaCost.Should().Be("{W}");
        card.HasSubtype(CardSubtype.Human).Should().BeTrue();
        card.HasSubtype(CardSubtype.Soldier).Should().BeTrue();
        (card.BasePower, card.BaseToughness).Should().Be((1, 2));
        card.Owner.Should().BeSameAs(game.Alice);
        card.Controller.Should().BeSameAs(game.Alice);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HeroicAddsACounterAndProtectsOnlyHopliteUntilCleanup(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var foe = game.Players[^1];
        var hoplite = (Creature)game.Place(you, "Favored Hoplite");
        var other = game.Place(you, "Grizzly Bears");
        var source = game.Place(foe, "Hill Giant");
        var spell = game.Place(you, "Giant Growth", ZoneType.Hand);
        game.AddMana(you, "G");

        (await game.CastAsync(you, spell, hoplite)).Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();

        hoplite.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        using var scope = game.Game.EnterScope();
        DamageFunnel.Deal(hoplite, 1, source).Should().Be(0);
        DamageFunnel.Deal(hoplite, 1, source, combat: true).Should().Be(0);
        DamageFunnel.Deal(other, 1, source).Should().Be(1);
        game.Services.Replacements.ExpireEndOfTurn();
        DamageFunnel.Deal(hoplite, 1, source).Should().Be(1);
    }

    [Theory]
    [InlineData("Opt", "U", false, false)]
    [InlineData("Giant Growth", "G", false, true)]
    [InlineData("Giant Growth", "G", true, false)]
    public async Task HeroicNeedsATargetingSpellCastByHoplitesController(string name, string mana, bool opponent, bool otherTarget)
    {
        using var game = new TestGame();
        var caster = opponent ? game.Bob : game.Alice;
        var hoplite = game.Place(game.Alice, "Favored Hoplite");
        var other = game.Place(game.Alice, "Grizzly Bears");
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        object[] targets = name == "Opt" ? [] : [otherTarget ? other : hoplite];

        (await game.CastAsync(caster, spell, targets)).Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
    }
}

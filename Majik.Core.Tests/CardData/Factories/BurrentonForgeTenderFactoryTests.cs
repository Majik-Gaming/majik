using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "W")]
public class BurrentonForgeTenderFactoryTests
{
    [Fact]
    public void Burrenton_HasItsPrintedCharacteristicsAndProtection()
    {
        using var game = new TestGame();
        var card = (Creature)game.Game.CreateCard(game.Alice, "Burrenton Forge-Tender");

        card.ManaCost.Should().Be("{W}");
        card.HasSubtype(CardSubtype.Kithkin).Should().BeTrue();
        card.HasSubtype(CardSubtype.Wizard).Should().BeTrue();
        card.BasePower.Should().Be(1);
        card.BaseToughness.Should().Be(1);
        card.Controller.Should().BeSameAs(game.Alice);
        card.Abilities.OfType<ProtectionAbility>().Single().Quality.Should().Be("red");
    }

    [Fact]
    public async Task Burrenton_PaysFirstAndPreventsOnlyTheRedSourceChosenOnResolution()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var foe = game.Bob;
        var card = (Creature)game.Place(you, "Burrenton Forge-Tender");
        var named = game.Place(foe, new Creature("Named red source", "{R}", 2, 2));
        var other = game.Place(foe, new Creature("Other red source", "{R}", 2, 2));
        var target = game.Place(you, new Creature("Damage recipient", "{W}", 4, 4));
        var ability = card.Abilities.OfType<IActivatedAbility>().Single();
        game.Script(you).QueueFromPile(named);

        (await game.ActivateAsync(you, ability)).Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Graveyard);
        game.Script(you).TargetRequestsSeen.Should().BeEmpty();
        await game.ResolveAsync();

        using var scope = game.Game.EnterScope();
        DamageFunnel.Deal(you, 1, named).Should().Be(0);
        DamageFunnel.Deal(target, 1, named, combat: true).Should().Be(0);
        DamageFunnel.Deal(you, 1, other).Should().Be(1);
        game.Services.Replacements.ExpireEndOfTurn();
        DamageFunnel.Deal(target, 1, named).Should().Be(1);
    }
}

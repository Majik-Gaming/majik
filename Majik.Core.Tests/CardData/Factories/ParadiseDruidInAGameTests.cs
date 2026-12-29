using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "G")]
public sealed class ParadiseDruidInAGameTests
{
    [Fact]
    public void TheBuiltCardHasItsPrintedSizeAndMana()
    {
        using var game = new TestGame();
        var card = (Creature)game.Place(game.Alice, "Paradise Druid");
        card.Name.Should().Be("Paradise Druid");
        card.ManaCost.Should().Be("{1}{G}");
        card.BasePower.Should().Be(2);
        card.BaseToughness.Should().Be(1);
        card.HasSubtype(CardSubtype.Elf).Should().BeTrue();
        card.HasSubtype(CardSubtype.Druid).Should().BeTrue();
        card.Owner.Should().BeSameAs(game.Alice);
        card.Controller.Should().BeSameAs(game.Alice);
        var mana = card.Abilities.OfType<ManaAbility>().ToArray();
        mana.Select(ability => ability.ManaGenerated?.ToString()).Should().BeEquivalentTo(new[] { "B", "G", "R", "U", "W" });
        card.ClearSummoningSickness();
        var green = mana.Single(a => a.ManaGenerated?.ToString() == "G");
        green.CanActivate().Should().BeTrue();
        green.Activate().ToString().Should().Be("G");
        card.IsTapped.Should().BeTrue();
    }

    [Fact]
    public void TargetsFollowTheDruidsCurrentTapState()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, "Paradise Druid");
        var creatures = new TargetTypeFilter("target creature").Creatures();
        TargetLegality.IsLegal(creatures, card, game.Alice).Should().BeTrue();
        TargetLegality.IsLegal(creatures, card, game.Bob).Should().BeFalse();
        card.Tap();
        TargetLegality.IsLegal(creatures, card, game.Bob).Should().BeTrue();
        card.Untap();
        TargetLegality.IsLegal(creatures, card, game.Bob).Should().BeFalse();
    }
}

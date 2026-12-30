using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class KarnTheGreatCreatorTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Karn_IsLegendaryPlaneswalker_Karn_5Loyalty_AtCost4()
    {
        var karn = (Planeswalker)NamedCardFactory.Create("Karn, the Great Creator", _alice);

        karn.Name.Should().Be("Karn, the Great Creator");
        karn.ManaCost.Should().Be("{4}");
        karn.HasType(CardType.Planeswalker).Should().BeTrue();
        karn.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        karn.HasSubtype(CardSubtype.Karn).Should().BeTrue();
        karn.Loyalty.Should().Be(5);
        karn.StartingLoyalty.Should().Be(5);
        karn.Owner.Should().BeSameAs(_alice);
        karn.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Karn_HasTwoLoyaltyAbilities_Plus1_Minus2()
    {
        var karn = (Planeswalker)NamedCardFactory.Create("Karn, the Great Creator", _alice);
        var loyaltyAbilities = karn.Abilities.OfType<LoyaltyAbility>().ToList();

        loyaltyAbilities.Should().HaveCount(2);
        loyaltyAbilities.Select(a => a.LoyaltyChange)
            .Should().BeEquivalentTo(new[] { +1, -2 });
    }

    [Fact]
    public void NamedCardFactory_Dispatches_Karn()
    {
        var card = NamedCardFactory.Create("Karn, the Great Creator", _alice);

        card.Should().BeOfType<Planeswalker>();
        card.Name.Should().Be("Karn, the Great Creator");
        card.HasType(CardType.Planeswalker).Should().BeTrue();
        card.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        card.HasSubtype(CardSubtype.Karn).Should().BeTrue();
        ((Planeswalker)card).Loyalty.Should().Be(5);
        card.Abilities.OfType<LoyaltyAbility>().Should().HaveCount(2);
    }
}

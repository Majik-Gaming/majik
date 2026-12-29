using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "M")]
public class IgneousPouncerFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void IgneousPouncer_Identity_Elemental51()
    {
        var card = (Creature)NamedCardFactory.Create("Igneous Pouncer", _alice);

        card.Name.Should().Be("Igneous Pouncer");
        card.ManaCost.ToString().Should().Be("{4}{B}{R}");
        card.BasePower.Should().Be(5);
        card.BaseToughness.Should().Be(1);
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSubtype(CardSubtype.Elemental).Should().BeTrue();
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void IgneousPouncer_Cycling_DiscardSelfCost_FromLibrary_CannotPay()
    {
        var card = (Creature)NamedCardFactory.Create("Igneous Pouncer", _alice);
        card.SetZone(ZoneType.Library);
        _alice.Zones.Library.AddCard(card);

        var cycling = card.Abilities.OfType<ActivatedAbility>().First();
        var discardCost = cycling.Costs.OfType<DiscardSelfCost>().Single();

        discardCost.CanPay(_alice).Should().BeFalse(
            "CR 702.32a — cycling activates only from hand");
    }
}

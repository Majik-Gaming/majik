using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>The generated Vehicle keeps the printed identity through both build routes.</summary>
public class EsikasChariotTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    [Fact]
    public void EsikasChariot_Identity()
    {
        var c = (Artifact)_game.Game.CreateCard(_alice, "Esika's Chariot");

        c.Name.Should().Be("Esika's Chariot");
        c.HasType(CardType.Artifact).Should().BeTrue(
            "Esika's Chariot is an Artifact (CR 301.1 / 302.1 — Artifact Vehicle)");
        c.HasType(CardType.Creature).Should().BeFalse(
            "CR 301.7: a Vehicle is not a creature until it is crewed");
        c.HasSupertype(CardSupertype.Legendary).Should().BeTrue(
            "Esika's Chariot is Legendary");
        c.HasSubtype(CardSubtype.Vehicle).Should().BeTrue(
            "Vehicle subtype required for CR 702.122 crew");
        c.PrintedPowerToughness.Should().Be((4, 4));
        c.ManaCost.Should().Be("{3}{G}");
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void EsikasChariot_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Esika's Chariot", _alice);

        c.Should().BeOfType<Artifact>();
        c.Name.Should().Be("Esika's Chariot");
        c.HasType(CardType.Artifact).Should().BeTrue();
        c.HasType(CardType.Creature).Should().BeFalse(
            "CR 301.7: a Vehicle is not a creature until it is crewed");
        c.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        c.HasSubtype(CardSubtype.Vehicle).Should().BeTrue();
    }
}

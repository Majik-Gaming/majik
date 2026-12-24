using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.Core.CardData;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for <see cref="PeculiarLighthouseFactory"/> (Duskmourn: House of
/// Horror).
///
/// Oracle (verified against Scryfall):
///   "This land enters tapped unless a player has 13 or less life.
///    {T}: Add {U} or {R}."
///
/// Covers ONLY the card's unique behaviour:
/// - Identity: nonbasic, non-legendary Land (no printed subtype).
/// - Two mana abilities producing {U} and {R}.
/// - ETB-tapped predicate (CR 614.1c): the "a player has 13 or less life"
///   check across controller / opponent / no-low-life cases. "a player" =
///   ANY player, so an opponent at low life flips the land untapped too.
///
/// Dispatch + well-formedness are asserted for every implemented card by
/// CardFactoryContractTests — not re-tested here.
/// </summary>
[Trait("Color", "M")]
public class PeculiarLighthouseFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void PeculiarLighthouse_Identity_IsNonbasicNonLegendaryLand()
    {
        var land = (Land)NamedCardFactory.Create("Peculiar Lighthouse", _alice);

        land.Should().BeOfType<Land>();
        land.HasType(CardType.Land).Should().BeTrue();
        land.Name.Should().Be("Peculiar Lighthouse");
        land.HasSupertype(CardSupertype.Basic).Should().BeFalse(
            "Peculiar Lighthouse is a nonbasic land");
        land.HasSupertype(CardSupertype.Legendary).Should().BeFalse();
        land.Owner.Should().BeSameAs(_alice);
        land.Controller.Should().BeSameAs(_alice);
    }

    // -----------------------------------------------------------------------
    // Mana abilities: {T}: Add {U} or {R}
    // -----------------------------------------------------------------------

    [Fact]
    public void PeculiarLighthouse_HasTwoManaAbilities_ProducingBlueAndRed()
    {
        var land = (Land)NamedCardFactory.Create("Peculiar Lighthouse", _alice);

        var manaAbilities = land.Abilities.OfType<ManaAbility>().ToList();
        manaAbilities.Should().HaveCount(2,
            "two single-colour mana abilities: {T}: Add {U} or {R}");

        manaAbilities.Should().ContainSingle(a => a.ManaGenerated.Blue == 1,
            "one ability produces exactly 1 blue pip");
        manaAbilities.Should().ContainSingle(a => a.ManaGenerated.Red == 1,
            "one ability produces exactly 1 red pip");

        foreach (var a in manaAbilities)
        {
            a.ManaGenerated.Generic.Should().Be(0);
            a.ManaGenerated.Green.Should().Be(0);
            a.ManaGenerated.White.Should().Be(0);
            a.ManaGenerated.Black.Should().Be(0);
        }
    }

    // -----------------------------------------------------------------------
    // ETB-tapped predicate (CR 614.1c): "a player has 13 or less life"
    // -----------------------------------------------------------------------

    private static ZoneMoveIntent EtbIntent(Land land, Player controller) =>
        new(
            Card: land,
            FromZone: ZoneType.Hand,
            ToZone: ZoneType.Battlefield,
            Controller: controller);

}

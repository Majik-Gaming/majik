using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.Core.Payments;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for Grist, the Hunger Tide.
///
/// Covers:
/// - Card identity: Legendary Planeswalker with loyalty 3
/// - Zone-conditional CDA (CR 604.3): 1/1 Insect Creature off the battlefield,
///   only a Planeswalker on the battlefield
/// - Grist subtype always present; Insect subtype only off the battlefield
/// - Owner/controller assignment
/// - Green Sun's Zenith integration: Grist is found because HasType(Creature) == true
///   in the library (off battlefield)
/// </summary>
public class GristTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Card identity / types
    // -----------------------------------------------------------------------

    [Fact]
    public void Grist_IsLegendaryPlaneswalker()
    {
        var grist = (Planeswalker)NamedCardFactory.Create("Grist, the Hunger Tide", _alice);

        grist.HasType(CardType.Planeswalker).Should().BeTrue("Grist is a Planeswalker");
        grist.HasSupertype(CardSupertype.Legendary).Should().BeTrue("Grist is Legendary");
    }

    [Fact]
    public void Grist_OffBattlefield_HasCreatureType_ForTutorTargeting()
    {
        // CR 604.3 — off the battlefield Grist is a 1/1 Insect creature in
        // addition to its other types. A fresh card defaults to the Library
        // zone, so HasType(Creature) is true (creature tutors find it).
        var grist = (Planeswalker)NamedCardFactory.Create("Grist, the Hunger Tide", _alice);

        foreach (var z in new[] { ZoneType.Library, ZoneType.Hand,
                                  ZoneType.Graveyard, ZoneType.Exile, ZoneType.Stack })
        {
            grist.SetZone(z);
            grist.HasType(CardType.Creature).Should().BeTrue(
                $"Grist is a creature in zone {z} (off battlefield, CR 604.3)");
            grist.HasSubtype(CardSubtype.Insect).Should().BeTrue(
                $"Grist is an Insect in zone {z} (off battlefield, CR 604.3)");
            grist.OffBattlefieldPower.Should().Be(1);
            grist.OffBattlefieldToughness.Should().Be(1);
        }
    }

    [Fact]
    public void Grist_OnBattlefield_IsOnlyPlaneswalker_NotCreature()
    {
        // CR 604.3 — the conditional toggles OFF on the battlefield: there Grist
        // is ONLY a Planeswalker (not a creature, not an Insect).
        var grist = (Planeswalker)NamedCardFactory.Create("Grist, the Hunger Tide", _alice);
        grist.SetZone(ZoneType.Battlefield);

        grist.HasType(CardType.Planeswalker).Should().BeTrue("Grist is always a Planeswalker");
        grist.HasType(CardType.Creature).Should().BeFalse(
            "on the battlefield Grist is NOT a creature (CR 604.3)");
        grist.HasSubtype(CardSubtype.Insect).Should().BeFalse(
            "on the battlefield Grist is NOT an Insect (CR 604.3)");
        grist.HasSubtype(CardSubtype.Grist).Should().BeTrue(
            "the printed Grist subtype is present in every zone");
    }

    [Fact]
    public void Grist_OffBattlefield_HasInsectSubtype()
    {
        var grist = (Planeswalker)NamedCardFactory.Create("Grist, the Hunger Tide", _alice);
        grist.SetZone(ZoneType.Graveyard);

        grist.HasSubtype(CardSubtype.Insect).Should().BeTrue();
    }

    [Fact]
    public void Grist_HasGristSubtype()
    {
        var grist = (Planeswalker)NamedCardFactory.Create("Grist, the Hunger Tide", _alice);

        grist.HasSubtype(CardSubtype.Grist).Should().BeTrue();
    }

    [Fact]
    public void Grist_HasLoyalty3()
    {
        var grist = (Planeswalker)NamedCardFactory.Create("Grist, the Hunger Tide", _alice);

        grist.Loyalty.Should().Be(3);
        grist.StartingLoyalty.Should().Be(3);
    }

    [Fact]
    public void Grist_OwnerAndControllerAreSet()
    {
        var grist = (Planeswalker)NamedCardFactory.Create("Grist, the Hunger Tide", _alice);

        grist.Owner.Should().BeSameAs(_alice);
        grist.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Grist_ManaCostAndName()
    {
        var grist = (Planeswalker)NamedCardFactory.Create("Grist, the Hunger Tide", _alice);

        grist.Name.Should().Be("Grist, the Hunger Tide");
        grist.ManaCost.Should().Be("{1}{B}{G}");
    }

    // -----------------------------------------------------------------------
    // NamedCardFactory route
    // -----------------------------------------------------------------------

    [Fact]
    public void NamedCardFactory_CreatesGrist()
    {
        var card = NamedCardFactory.Create("Grist, the Hunger Tide", _alice);

        card.Should().NotBeNull();
        card.Name.Should().Be("Grist, the Hunger Tide");
        card.HasType(CardType.Planeswalker).Should().BeTrue();
        // Fresh card defaults to the Library zone (off battlefield), so the CDA
        // applies and the Creature type is present.
        card.HasType(CardType.Creature).Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // Control cases: the off-battlefield CDA hook must not affect normal cards.
    // -----------------------------------------------------------------------

    [Fact]
    public void NormalPlaneswalker_NeverGainsCreatureType_InAnyZone()
    {
        var koth = KothOfTheHammerFactory.Create(_alice);

        foreach (var z in new[] { ZoneType.Library, ZoneType.Hand, ZoneType.Graveyard,
                                  ZoneType.Exile, ZoneType.Stack, ZoneType.Battlefield })
        {
            koth.SetZone(z);
            koth.HasType(CardType.Planeswalker).Should().BeTrue();
            koth.HasType(CardType.Creature).Should().BeFalse(
                $"Koth has no off-battlefield CDA; it is never a creature (zone {z})");
        }
        koth.OffBattlefieldPower.Should().BeNull();
        koth.OffBattlefieldToughness.Should().BeNull();
    }

    [Fact]
    public void NormalCreature_KeepsCreatureType_OnAndOffBattlefield()
    {
        var bear = new Creature("Grizzly Bears", "{1}{G}", 2, 2,
            subtypes: new[] { CardSubtype.Bear });

        foreach (var z in new[] { ZoneType.Library, ZoneType.Graveyard,
                                  ZoneType.Battlefield })
        {
            bear.SetZone(z);
            bear.HasType(CardType.Creature).Should().BeTrue(
                $"a normal creature is a creature in every zone (zone {z})");
            bear.HasType(CardType.Planeswalker).Should().BeFalse();
            bear.HasSubtype(CardSubtype.Insect).Should().BeFalse(
                "no off-battlefield CDA grants the Bear the Insect subtype");
        }
        bear.OffBattlefieldPower.Should().BeNull();
        bear.OffBattlefieldToughness.Should().BeNull();
    }

    // -----------------------------------------------------------------------
    // Green Sun's Zenith integration
    // Verifies Grist is found by GSZ because HasType(Creature) == true and
    // it is green (B/G pips) with mana value 3 (1 generic + B + G).
    // -----------------------------------------------------------------------

    [Fact]
    public void GreenSunsZenith_CanTutorGrist_BecauseItHasCreatureType()
    {
        var alice = new Player("Alice", 20);
        var grist = (Planeswalker)NamedCardFactory.Create("Grist, the Hunger Tide", alice);
        grist.SetZone(ZoneType.Library);
        alice.Zones.Library.AddCard(grist);

        var def = OracleSpellBinder.Bind(
            new CardEntity
            {
                Name = "Green Sun's Zenith",
                ManaCost = "{X}{G}",
                OracleText =
                    "Search your library for a green creature card with mana value X or less, " +
                    "put it onto the battlefield, then shuffle. " +
                    "Shuffle Green Sun's Zenith into its owner's library.",
            },
            alice, raw => raw, null);

        def.Should().NotBeNull();

        // X = 3: Grist's CMC is 3 (1 generic + B + G pip), so X=3 exactly meets it.
        var chosen = new ChosenSpellParams(null, X: 3,
            new IReadOnlyList<object>[0], PaymentPlan.Empty);
        foreach (var e in def!.EffectFactory(chosen)) e.Execute();

        alice.Zones.Battlefield.GetCards().Should().Contain(grist,
            "GSZ with X=3 should find Grist (CMC 3, green, HasType(Creature))");
        alice.Zones.Library.GetCards().Should().NotContain(grist);
    }

    [Fact]
    public void GreenSunsZenith_XTooLow_DoesNotTutorGrist()
    {
        var alice = new Player("Alice", 20);
        var grist = (Planeswalker)NamedCardFactory.Create("Grist, the Hunger Tide", alice);
        grist.SetZone(ZoneType.Library);
        alice.Zones.Library.AddCard(grist);

        var def = OracleSpellBinder.Bind(
            new CardEntity
            {
                Name = "Green Sun's Zenith",
                ManaCost = "{X}{G}",
                OracleText =
                    "Search your library for a green creature card with mana value X or less, " +
                    "put it onto the battlefield, then shuffle. " +
                    "Shuffle Green Sun's Zenith into its owner's library.",
            },
            alice, raw => raw, null);

        def.Should().NotBeNull();

        // X = 2: Grist's CMC is 3 — should not be found.
        var chosen = new ChosenSpellParams(null, X: 2,
            new IReadOnlyList<object>[0], PaymentPlan.Empty);
        foreach (var e in def!.EffectFactory(chosen)) e.Execute();

        alice.Zones.Library.GetCards().Should().Contain(grist,
            "GSZ with X=2 should not find Grist (CMC 3 > 2)");
        alice.Zones.Battlefield.GetCards().Should().NotContain(grist);
    }

    // -----------------------------------------------------------------------
    // Loyalty abilities — present on the routed/factory build
    // -----------------------------------------------------------------------

    [Fact]
    public void Grist_HasThreeLoyaltyAbilities_Plus1_Minus2_Minus5()
    {
        var grist = (Planeswalker)NamedCardFactory.Create("Grist, the Hunger Tide", _alice);
        var loyalty = grist.Abilities.OfType<LoyaltyAbility>().ToList();

        loyalty.Should().HaveCount(3);
        loyalty.Select(a => a.LoyaltyChange)
            .Should().BeEquivalentTo(new[] { +1, -2, -5 });
    }

    [Fact]
    public void NamedCardFactory_Grist_HasLoyaltyAbilities()
    {
        // The source generator must route dispatch to Create(owner) (which
        // attaches loyalty abilities), NOT the bare Define() shape.
        var card = NamedCardFactory.Create("Grist, the Hunger Tide", _alice);

        card.Should().BeOfType<Planeswalker>();
        ((Planeswalker)card).Abilities.OfType<LoyaltyAbility>()
            .Should().HaveCount(3, "the routed build must keep the loyalty abilities");
    }
}

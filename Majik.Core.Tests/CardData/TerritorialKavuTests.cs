using Majik.Core.Tests.Helpers;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="TerritorialKavuFactory"/>.
///
/// Covers:
/// - Identity (name, type Creature, P/T 2/2, Kavu subtype, mana cost,
///   owner/controller).
/// - <see cref="NamedCardFactory"/> dispatch.
/// - Domain P/T pump (Layer 7c):
///   - 0 basic land types → 0/0.
///   - 3 basic land types → 3/3.
///   - 5 basic land types → 5/5.
///   - Only the controller's lands count (opponent's lands don't).
///   - Non-basic land types (Wastes) don't count.
/// - The attack trigger fires only on Kavu itself (not other attackers). Its
///   two modes are played in real games (TerritorialKavuInAGameTests).
/// </summary>
public class TerritorialKavuTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);
    private readonly ContinuousEffectsService _effects = new();
    private readonly EventBus _bus = new();
    private readonly ZoneService _zones;

    public TerritorialKavuTests()
    {
        _zones = new ZoneService(_bus);
    }

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void TerritorialKavu_Identity()
    {
        var kavu = TerritorialKavuFactory.Create(_alice);

        kavu.Name.Should().Be("Territorial Kavu");
        kavu.HasType(CardType.Creature).Should().BeTrue();
        kavu.Power.Should().Be(0);
        kavu.Toughness.Should().Be(0);
        kavu.HasSubtype(CardSubtype.Kavu).Should().BeTrue("Territorial Kavu is a Kavu (CR 205.3m)");
        kavu.ManaCost.Should().Be("{R}{G}");
        kavu.Owner.Should().BeSameAs(_alice);
        kavu.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void TerritorialKavu_DispatchesViaNamedCardFactory()
    {
        var card = NamedCardFactory.Create("Territorial Kavu", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Territorial Kavu");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSubtype(CardSubtype.Kavu).Should().BeTrue();
        card.ManaCost.Should().Be("{R}{G}");
    }

    // -----------------------------------------------------------------------
    // Domain P/T pump — Layer 7c static effect
    // -----------------------------------------------------------------------

    [Fact]
    public void TerritorialKavu_Domain_ZeroBasicLandTypes_IsZeroZero()
    {
        // With no lands on battlefield, domain count = 0.
        var kavu = TerritorialKavuFactory.Create(_alice).InGame(_effects, _alice, _bob);
        _zones.MoveCard(kavu, ZoneType.Library, ZoneType.Battlefield, _alice);

        var chars = _effects.Compute(kavu);

        chars.Power.Should().Be(0, "no basic land types");
        chars.Toughness.Should().Be(0, "no basic land types");
    }

    [Fact]
    public void TerritorialKavu_Domain_ThreeBasicLandTypes_IsThreeThree()
    {
        // Forest + Island + Plains on the battlefield under Alice.
        var kavu = TerritorialKavuFactory.Create(_alice).InGame(_effects, _alice, _bob);
        _zones.MoveCard(kavu, ZoneType.Library, ZoneType.Battlefield, _alice);

        AddLand(_alice, CardSubtype.Forest);
        AddLand(_alice, CardSubtype.Island);
        AddLand(_alice, CardSubtype.Plains);

        var chars = _effects.Compute(kavu);

        chars.Power.Should().Be(3, "three basic land types");
        chars.Toughness.Should().Be(3, "three basic land types");
    }

    [Fact]
    public void TerritorialKavu_Domain_FiveBasicLandTypes_IsFiveFive()
    {
        // All five basic land types under Alice.
        var kavu = TerritorialKavuFactory.Create(_alice).InGame(_effects, _alice, _bob);
        _zones.MoveCard(kavu, ZoneType.Library, ZoneType.Battlefield, _alice);

        AddLand(_alice, CardSubtype.Forest);
        AddLand(_alice, CardSubtype.Island);
        AddLand(_alice, CardSubtype.Plains);
        AddLand(_alice, CardSubtype.Swamp);
        AddLand(_alice, CardSubtype.Mountain);

        var chars = _effects.Compute(kavu);

        chars.Power.Should().Be(5, "five basic land types");
        chars.Toughness.Should().Be(5, "five basic land types");
    }

    [Fact]
    public void TerritorialKavu_Domain_DuplicateLandTypes_CountOnce()
    {
        // Two Forests: domain should still be 1 (not 2).
        var kavu = TerritorialKavuFactory.Create(_alice).InGame(_effects, _alice, _bob);
        _zones.MoveCard(kavu, ZoneType.Library, ZoneType.Battlefield, _alice);

        AddLand(_alice, CardSubtype.Forest);
        AddLand(_alice, CardSubtype.Forest); // duplicate

        var chars = _effects.Compute(kavu);

        chars.Power.Should().Be(1, "two Forests are one land type");
        chars.Toughness.Should().Be(1, "two Forests are one land type");
    }

    [Fact]
    public void TerritorialKavu_Domain_WastesDoesNotCount()
    {
        // Wastes is a basic land but NOT a basic land TYPE (CR 702.16 / 305.6).
        var kavu = TerritorialKavuFactory.Create(_alice).InGame(_effects, _alice, _bob);
        _zones.MoveCard(kavu, ZoneType.Library, ZoneType.Battlefield, _alice);

        AddLand(_alice, CardSubtype.Wastes);

        var chars = _effects.Compute(kavu);

        chars.Power.Should().Be(0, "Wastes is not a basic land type");
        chars.Toughness.Should().Be(0, "Wastes is not a basic land type");
    }

    [Fact]
    public void TerritorialKavu_Domain_OpponentLandsDoNotCount()
    {
        // Bob controls basic lands — they should not boost Alice's Kavu.
        var kavu = TerritorialKavuFactory.Create(_alice).InGame(_effects, _alice, _bob);
        _zones.MoveCard(kavu, ZoneType.Library, ZoneType.Battlefield, _alice);

        // Bob has all five basic land types.
        AddLand(_bob, CardSubtype.Forest);
        AddLand(_bob, CardSubtype.Island);
        AddLand(_bob, CardSubtype.Plains);
        AddLand(_bob, CardSubtype.Swamp);
        AddLand(_bob, CardSubtype.Mountain);

        var chars = _effects.Compute(kavu);

        chars.Power.Should().Be(0, "only the lands you control count");
        chars.Toughness.Should().Be(0, "only the lands you control count");
    }

    [Fact]
    public void TerritorialKavu_Domain_AppliesOffTheBattlefield()
    {
        var kavu = TerritorialKavuFactory.Create(_alice).InGame(_effects, _alice);
        var forest = new Land("Forest", subtypes: new[] { CardSubtype.Forest });
        forest.SetOwner(_alice);
        forest.SetController(_alice);
        forest.SetZone(ZoneType.Battlefield);
        _alice.Zones.Battlefield.AddCard(forest);
        _alice.Zones.Hand.AddCard(kavu);

        kavu.Power.Should().Be(1, "CR 604.3 — a characteristic-defining ability works in every zone");
        kavu.Toughness.Should().Be(1);
    }

    // -----------------------------------------------------------------------

    [Fact]
    public void TerritorialKavu_AttackTrigger_FiresOnlyForKavuItself()
    {
        var kavu = TerritorialKavuFactory.Create(_alice);
        _alice.Zones.Battlefield.AddCard(kavu);
        kavu.SetZone(ZoneType.Battlefield);

        var attackTrigger = kavu.Abilities.OfType<TriggeredAbility>()
            .Single(t => t.Condition is EventTriggerCondition<CreatureAttacksEvent>);

        // Event for Kavu itself should trigger.
        var kavuAttacks = new CreatureAttacksEvent(kavu, _bob);
        attackTrigger.IsTriggered(kavuAttacks).Should().BeTrue(
            "attack trigger matches CreatureAttacksEvent where the attacker IS Territorial Kavu");

        // Event for a different attacker should NOT trigger.
        var other = new Creature("Llanowar Elves", "G", 1, 1);
        other.SetOwner(_alice);
        other.SetController(_alice);
        other.SetZone(ZoneType.Battlefield);
        var otherAttacks = new CreatureAttacksEvent(other, _bob);
        attackTrigger.IsTriggered(otherAttacks).Should().BeFalse(
            "per-attacker trigger only fires for Territorial Kavu itself (Triggers.OnAttackSelf)");
    }

    // -----------------------------------------------------------------------
    // Helpers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Create a land with the given basic subtype, set it under
    /// <paramref name="controller"/>'s control on the battlefield.
    /// </summary>
    private static void AddLand(Player controller, CardSubtype subtype)
    {
        var land = new Land(subtype.ToString(), supertypes: null, subtypes: new[] { subtype });
        land.SetOwner(controller);
        land.SetController(controller);
        controller.Zones.Battlefield.AddCard(land);
        land.SetZone(ZoneType.Battlefield);
    }
}

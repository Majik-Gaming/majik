using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;
using Artifact = Majik.Core.Cards.Artifact;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="SojournersCompanionFactory"/>.
///
/// Card: Sojourner's Companion — Artifact Creature — Salamander {6} 4/4
/// (Modern Horizons 2).
///   "Affinity for artifacts (This spell costs {1} less to cast for each
///    artifact you control.)
///    Artifact landcycling {2}"
///
/// Covers:
///   - Identity (name, dual types Artifact + Creature, subtype Salamander,
///     mana cost {6}, 4/4, owner/controller).
///   - NamedCardFactory dispatch returns a Creature with the Affinity
///     cost reducer + Affinity keyword marker.
///   - Affinity for artifacts (CR 702.40) — generic reduction; floor-at-
///     zero (CR 117.7c).
/// </summary>
public class SojournersCompanionTests
{
    private readonly Player _alice = new("Alice", 20);

    private static void PutOnBattlefield(Player owner, Card card)
    {
        card.SetOwner(owner);
        card.SetController(owner);
        owner.Zones.Battlefield.AddCard(card);
        card.SetZone(ZoneType.Battlefield);
    }

    private static Land MakeBasicLand(string name, Player owner, CardSubtype subtype)
    {
        var land = new Land(name, new[] { CardSupertype.Basic }, new[] { subtype });
        land.SetOwner(owner);
        land.SetController(owner);
        owner.Zones.Library.AddCard(land);
        land.SetZone(ZoneType.Library);
        return land;
    }

    private static Land MakeNonbasicLand(string name, Player owner)
    {
        var land = new Land(name, supertypes: null, subtypes: null);
        land.SetOwner(owner);
        land.SetController(owner);
        owner.Zones.Library.AddCard(land);
        land.SetZone(ZoneType.Library);
        return land;
    }

    private static ActivatedAbility GetTutorAbility(Creature card)
        => card.Abilities.OfType<ActivatedAbility>().Single();

    // -------------------------------------------------------------------------
    // Identity + dispatch
    // -------------------------------------------------------------------------

    [Fact]
    public void SojournersCompanion_Identity()
    {
        var c = SojournersCompanionFactory.Create(_alice);

        c.Name.Should().Be("Sojourner's Companion");
        c.ManaCost.Should().Be("{7}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasType(CardType.Artifact).Should().BeTrue("Sojourner's Companion is an Artifact Creature (CR 301.1 / 302.1)");
        // CR 205.3m — seed type line is "Artifact Creature — Salamander".
        c.HasSubtype(CardSubtype.Salamander).Should().BeTrue();
        c.HasSubtype(CardSubtype.Thopter).Should().BeFalse();
        c.HasSubtype(CardSubtype.Knight).Should().BeFalse();
        c.Power.Should().Be(4);
        c.Toughness.Should().Be(4);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void SojournersCompanion_DispatchesViaNamedCardFactory()
    {
        var c = NamedCardFactory.Create("Sojourner's Companion", _alice);

        c.Should().BeOfType<Creature>();
        c.Name.Should().Be("Sojourner's Companion");
        c.HasType(CardType.Artifact).Should().BeTrue();
        c.HasSubtype(CardSubtype.Salamander).Should().BeTrue();
        c.HasSubtype(CardSubtype.Thopter).Should().BeFalse();
        c.HasSubtype(CardSubtype.Knight).Should().BeFalse();
        c.Abilities.OfType<CostModifierAbility>().Should().HaveCount(1,
            "the Affinity-for-artifacts cost reducer is attached");
        c.Abilities.OfType<KeywordAbility>()
            .Should().ContainSingle(k => k.Keyword == "Affinity",
                "the Affinity keyword marker is attached");
        c.Abilities.OfType<ActivatedAbility>().Should().BeEmpty("the card prints no activated ability on the battlefield");
    }

    // -------------------------------------------------------------------------
    // Affinity for artifacts (CR 702.40)
    // -------------------------------------------------------------------------

    [Fact]
    public void Affinity_NoArtifacts_FullSeven()
    {
        var companion = SojournersCompanionFactory.Create(_alice);
        _alice.Zones.Hand.AddCard(companion);
        companion.SetZone(ZoneType.Hand);

        var effective = CostReduction.GetEffectiveCost(companion, _alice);
        effective.Generic.Should().Be(7);
        effective.TotalValue.Should().Be(7);
    }

    [Fact]
    public void Affinity_ThreeArtifacts_GenericFour()
    {
        var companion = SojournersCompanionFactory.Create(_alice);
        _alice.Zones.Hand.AddCard(companion);
        companion.SetZone(ZoneType.Hand);

        for (var i = 0; i < 3; i++)
        {
            PutOnBattlefield(_alice, new Artifact($"Artifact {i}", "{0}"));
        }

        var effective = CostReduction.GetEffectiveCost(companion, _alice);
        effective.Generic.Should().Be(4, "{7} reduced by 3 → {4}");
    }

    [Fact]
    public void Affinity_SevenArtifacts_FreeCast()
    {
        // Headline dream: seven artifacts → cast Sojourner's Companion free.
        var companion = SojournersCompanionFactory.Create(_alice);
        _alice.Zones.Hand.AddCard(companion);
        companion.SetZone(ZoneType.Hand);

        for (var i = 0; i < 7; i++)
        {
            PutOnBattlefield(_alice, new Artifact($"Artifact {i}", "{0}"));
        }

        var effective = CostReduction.GetEffectiveCost(companion, _alice);
        effective.Generic.Should().Be(0, "{7} reduced by 7 → {0} (free)");
        effective.TotalValue.Should().Be(0);
    }

    [Fact]
    public void Affinity_EightArtifacts_FloorAtZero()
    {
        var companion = SojournersCompanionFactory.Create(_alice);
        _alice.Zones.Hand.AddCard(companion);
        companion.SetZone(ZoneType.Hand);

        for (var i = 0; i < 8; i++)
        {
            PutOnBattlefield(_alice, new Artifact($"Artifact {i}", "{0}"));
        }

        var effective = CostReduction.GetEffectiveCost(companion, _alice);
        effective.Generic.Should().Be(0, "floor-at-zero (CR 117.7c) — never negative");
    }

    // -------------------------------------------------------------------------
    // {2}, {T}, Sacrifice ~: Tutor a basic land -> battlefield tapped
    // -------------------------------------------------------------------------
}

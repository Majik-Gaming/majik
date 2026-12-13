using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Artifact = Majik.Core.Cards.Artifact;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="VaultSkirgeFactory"/>
/// (New Phyrexia, {2}{B/P}).
///
/// Artifact Creature — Imp 1/1. Oracle text:
///   "({B/P} can be paid with either {B} or 2 life.)
///    Flying, lifelink."
///
/// Covers:
///   - Identity (dual Artifact + Creature, Imp subtype, {1}{B/P} printed
///     printed cost, 1/1, owner/controller).
///   - NamedCardFactory dispatch.
///     at zero).
///   - Flying + Lifelink + Phyrexian keyword markers attached.
/// </summary>
[Trait("Color", "B")]
public class VaultSkirgeFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    private static void PutOnBattlefield(Player owner, Card card)
    {
        card.SetOwner(owner);
        card.SetController(owner);
        owner.Zones.Battlefield.AddCard(card);
        card.SetZone(ZoneType.Battlefield);
    }

    // -------------------------------------------------------------------------
    // Identity + dispatch
    // -------------------------------------------------------------------------

    [Fact]
    public void VaultSkirge_Identity()
    {
        var c = VaultSkirgeFactory.Create(_alice);

        c.Name.Should().Be("Vault Skirge");
        c.ManaCost.Should().Be("{1}{B/P}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasType(CardType.Artifact).Should().BeTrue(
            "Artifact Creature — CR 301.1 / 302.1");
        c.HasSubtype(CardSubtype.Imp).Should().BeTrue();
        c.BasePower.Should().Be(1);
        c.BaseToughness.Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
    // -------------------------------------------------------------------------
    // Keyword markers
    // -------------------------------------------------------------------------

    [Fact]
    public void VaultSkirge_AbilityList_HasFlyingLifelinkPhyrexianMarkers()
    {
        var c = VaultSkirgeFactory.Create(_alice);
        var kw = c.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword).ToList();

        kw.Should().Contain("Flying", "CR 702.9 — Flying marker");
        kw.Should().Contain("Lifelink", "CR 702.15 — Lifelink marker");
        kw.Should().NotContain("Affinity");
        kw.Should().Contain("Phyrexian",
            "CR 107.4f / 118.8 — Phyrexian-mana marker");
    }

    [Fact]
    public void VaultSkirge_HasNoCostReductionAbility()
    {
        var c = VaultSkirgeFactory.Create(_alice);

        c.Abilities.OfType<CostModifierAbility>().Should().BeEmpty();
        c.Abilities.OfType<CostReductionAbility>().Should().BeEmpty();
    }

    // -------------------------------------------------------------------------
    // Printed price (CR 107.4f, 601.2f)
    // -------------------------------------------------------------------------

    [Fact]
    public void NoArtifactsControlled_FullPrintedCost()
    {
        var skirge = VaultSkirgeFactory.Create(_alice);
        _alice.Zones.Hand.AddCard(skirge);
        skirge.SetZone(ZoneType.Hand);

        var effective = CostReduction.GetEffectiveCost(skirge, _alice);

        effective.Generic.Should().Be(1, "no artifacts → full {1} generic");
        effective.PhyrexianPips.Should().ContainSingle()
            .Which.Should().Be(ManaColor.Black,
                "the printed {B/P} phyrexian pip is present");
    }

    [Fact]
    public void TwoArtifactsControlled_FullPrintedCost()
    {
        var skirge = VaultSkirgeFactory.Create(_alice);
        PutOnBattlefield(_alice, new Artifact("First", "{0}"));
        PutOnBattlefield(_alice, new Artifact("Second", "{0}"));

        var cost = CostReduction.GetEffectiveCost(skirge, _alice);
        cost.Generic.Should().Be(1);
        cost.PhyrexianPips.Should().ContainSingle().Which.Should().Be(ManaColor.Black);
    }
}

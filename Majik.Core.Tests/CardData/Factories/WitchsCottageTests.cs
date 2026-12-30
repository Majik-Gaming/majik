using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Witch's Cottage — Land — Swamp (Throne of
/// Eldraine). Oracle:
///   "({T}: Add {B}.)
///    This land enters tapped unless you control three or more other Swamps.
///    When this land enters untapped, you may put target creature card from
///    your graveyard on top of your library."
///
/// Covers:
/// - Card identity (Land + Swamp subtype, nonbasic, non-legendary) + dispatch.
/// - {T}: Add {B} mana ability (exactly one ManaAbility producing black).
/// - Enters-untapped trigger shape: 1..1 creature target request.
/// </summary>
[Trait("Color", "C")]
public class WitchsCottageTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Card identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void WitchsCottage_IsLand_WithSwampSubtype_NonBasic()
    {
        var land = NamedCardFactory.Create("Witch's Cottage", _alice);

        land.HasType(CardType.Land).Should().BeTrue();
        land.HasSubtype(CardSubtype.Swamp).Should().BeTrue("Witch's Cottage is a land with the Swamp subtype");
        land.HasSupertype(CardSupertype.Basic).Should().BeFalse("Witch's Cottage is not a basic land");
        land.HasSupertype(CardSupertype.Legendary).Should().BeFalse();
        land.Name.Should().Be("Witch's Cottage");
        land.Owner.Should().BeSameAs(_alice);
        land.Controller.Should().BeSameAs(_alice);

        // Exactly one black ManaAbility + one enters-untapped TriggeredAbility.
        land.Abilities.OfType<ManaAbility>().Should().HaveCount(1);
        land.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1);
    }
    // -----------------------------------------------------------------------
    // {T}: Add {B}
    // -----------------------------------------------------------------------

    [Fact]
    public void WitchsCottage_ManaAbility_ProducesBlack()
    {
        var land = NamedCardFactory.Create("Witch's Cottage", _alice);

        var manaAbilities = land.Abilities.OfType<ManaAbility>().ToList();
        manaAbilities.Should().HaveCount(1);
        manaAbilities[0].ManaGenerated.Black.Should().Be(1);
        manaAbilities[0].ManaGenerated.Blue.Should().Be(0);
        manaAbilities[0].ManaGenerated.White.Should().Be(0);
        manaAbilities[0].ManaGenerated.Red.Should().Be(0);
        manaAbilities[0].ManaGenerated.Green.Should().Be(0);
    }

    // -----------------------------------------------------------------------
    // Enters-untapped trigger shape
    // -----------------------------------------------------------------------

    [Fact]
    public void WitchsCottage_EtbTrigger_HasCorrectTargetRequest()
    {
        var land = NamedCardFactory.Create("Witch's Cottage", _alice);

        var etb = land.Abilities.OfType<TriggeredAbility>().Single();
        etb.TargetRequests.Should().HaveCount(1);

        var req = etb.TargetRequests[0];
        req.MinTargets.Should().Be(1);
        req.MaxTargets.Should().Be(1);
        req.Description.Should().Contain("creature");
        req.Description.Should().Contain("graveyard");
        etb.ActiveZones.Should().Contain(ZoneType.Battlefield);
    }
}

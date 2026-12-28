using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Leyline Binding's built characteristics and domain cost reduction.</summary>
public class LeylineBindingTests
{
    private readonly Player _alice = new("Alice", 20);

    private static void AddBasic(Player owner, CardSubtype subtype, string name)
    {
        var land = new Land(name,
            supertypes: new[] { CardSupertype.Basic },
            subtypes: new[] { subtype })
        {
            Owner = owner,
            Controller = owner,
            Zone = ZoneType.Battlefield,
        };
        owner.Zones.Battlefield.AddCard(land);
    }

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void LeylineBinding_IsEnchantment_WithFiveGenericOneWhite()
    {
        var lb = LeylineBindingFactory.Create(_alice);

        lb.Name.Should().Be("Leyline Binding");
        lb.HasType(CardType.Enchantment).Should().BeTrue();
        lb.IsAura.Should().BeFalse("the current Leyline Binding is a plain Enchantment, not an Aura");
        lb.ManaCost.Should().Be("{5}{W}");
        lb.Owner.Should().BeSameAs(_alice);
        lb.Controller.Should().BeSameAs(_alice);
        lb.Abilities.OfType<TriggeredAbility>().Should().ContainSingle()
            .Which.TargetRequests.Should().ContainSingle("the enters ability targets a permanent");
    }

    [Fact]
    public void NamedCardFactory_Dispatches_LeylineBinding()
    {
        var lb = NamedCardFactory.Create("Leyline Binding", _alice);

        lb.Should().BeOfType<Enchantment>();
        lb.Name.Should().Be("Leyline Binding");
        lb.ManaCost.Should().Be("{5}{W}");
    }

    [Fact]
    public void LeylineBinding_HasFlashKeyword()
    {
        var lb = LeylineBindingFactory.Create(_alice);

        lb.Abilities.OfType<KeywordAbility>()
            .Should().Contain(k => k.Keyword == "Flash",
                "Leyline Binding has Flash (CR 702.8)");
    }

    // -----------------------------------------------------------------------
    // Domain cost reduction (CR 702.16 / CR 117.7)
    // -----------------------------------------------------------------------

    [Fact]
    public void LeylineBinding_NoBasicTypes_PaysFullFiveGenericOneWhite()
    {
        var lb = LeylineBindingFactory.Create(_alice);

        var effective = CostReduction.GetEffectiveCost(lb, _alice);

        effective.Generic.Should().Be(5, "no basic land types → no Domain reduction");
        effective.White.Should().Be(1, "the single coloured W pip is untouched (CR 118.7a)");
    }

    [Fact]
    public void LeylineBinding_ThreeBasicTypes_ReducesGenericByThree()
    {
        var lb = LeylineBindingFactory.Create(_alice);

        AddBasic(_alice, CardSubtype.Plains, "Plains");
        AddBasic(_alice, CardSubtype.Island, "Island");
        AddBasic(_alice, CardSubtype.Mountain, "Mountain");

        var effective = CostReduction.GetEffectiveCost(lb, _alice);

        effective.Generic.Should().Be(2, "{5} generic − {3} for three basic land types");
        effective.White.Should().Be(1, "coloured pips never reduce (CR 118.7a)");
    }

    [Fact]
    public void LeylineBinding_AllFiveBasicTypes_CollapsesToSingleWhite()
    {
        // The canonical "Leyline Binding turn-2 for {W}" case.
        var lb = LeylineBindingFactory.Create(_alice);

        AddBasic(_alice, CardSubtype.Plains, "Plains");
        AddBasic(_alice, CardSubtype.Island, "Island");
        AddBasic(_alice, CardSubtype.Swamp, "Swamp");
        AddBasic(_alice, CardSubtype.Mountain, "Mountain");
        AddBasic(_alice, CardSubtype.Forest, "Forest");

        var effective = CostReduction.GetEffectiveCost(lb, _alice);

        effective.Generic.Should().Be(0,
            "{5} generic − {5} for all five basic land types floors at zero");
        effective.White.Should().Be(1,
            "CR 118.7a — Domain only reduces generic mana; the W pip remains");
    }

    [Fact]
    public void LeylineBinding_DomainReducer_IsExactlyOnePerBasicType()
    {
        var lb = LeylineBindingFactory.Create(_alice);
        AddBasic(_alice, CardSubtype.Plains, "Plains");
        AddBasic(_alice, CardSubtype.Island, "Island");
        AddBasic(_alice, CardSubtype.Mountain, "Mountain");

        CostReduction.GetEffectiveCost(lb, _alice).Generic.Should().Be(2,
            "Domain returns 1 × number of distinct basic land types (CR 702.16)");
    }
}

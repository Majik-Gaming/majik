using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Giver of Runes, as built by <see cref="NamedCardFactory"/>: identity and the shape of its activation. What the
/// ability grants is played in real games (GiverOfRunesInAGameTests).
/// </summary>
[Trait("Color", "W")]
public class GiverOfRunesTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void GiverOfRunes_Identity()
    {
        var c = (Creature)NamedCardFactory.Create("Giver of Runes", _alice);

        c.Name.Should().Be("Giver of Runes");
        c.ManaCost.Should().Be("{W}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Kor).Should().BeTrue("Giver of Runes is a Kor");
        c.HasSubtype(CardSubtype.Cleric).Should().BeTrue("Giver of Runes is a Cleric");
        c.GetPower().Should().Be(1);
        c.GetToughness().Should().Be(2);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
    // -----------------------------------------------------------------------
    // Activated-ability shape
    // -----------------------------------------------------------------------

    [Fact]
    public void GiverOfRunes_Ability_HasTapCost_AndCreatureTargetRequest()
    {
        var c = (Creature)NamedCardFactory.Create("Giver of Runes", _alice);

        var ability = c.Abilities.OfType<ActivatedAbility>().Single();

        ability.Costs.OfType<AdditionalCost>().Should().ContainSingle()
            .Which.CostType.Should().Be(AdditionalCostType.Tap,
                "the printed activation cost is {T}");

        ability.TargetRequests.Should().ContainSingle();
        var request = ability.TargetRequests.Single();
        request.MinTargets.Should().Be(1);
        request.MaxTargets.Should().Be(1);
        request.Description.Should().Contain("another",
            "the ability targets ANOTHER creature you control (CR 602.1)");
    }

    // -----------------------------------------------------------------------
    // Resolution — protection grant
    // -----------------------------------------------------------------------

    // -----------------------------------------------------------------------
    // "Another" gate — cannot target itself (CR 602.1)
    // -----------------------------------------------------------------------

}

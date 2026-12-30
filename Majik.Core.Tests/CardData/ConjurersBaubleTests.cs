using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Card identity, ownership and announced cost and target counts.</summary>
public class ConjurersBaubleTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Card identity
    // -----------------------------------------------------------------------

    [Fact]
    public void ConjurersBauble_IsArtifact()
    {
        var bauble = NamedCardFactory.Create("Conjurer's Bauble", _alice);
        bauble.HasType(CardType.Artifact).Should().BeTrue();
    }

    [Fact]
    public void ConjurersBauble_NameIsCorrect()
    {
        var bauble = NamedCardFactory.Create("Conjurer's Bauble", _alice);
        bauble.Name.Should().Be("Conjurer's Bauble");
    }

    [Fact]
    public void ConjurersBauble_OwnerAndControllerAreSet()
    {
        var bauble = NamedCardFactory.Create("Conjurer's Bauble", _alice);
        bauble.Owner.Should().BeSameAs(_alice);
        bauble.Controller.Should().BeSameAs(_alice);
    }

    // -----------------------------------------------------------------------
    // Activated ability shape
    // -----------------------------------------------------------------------

    [Fact]
    public void ConjurersBauble_HasExactlyOneActivatedAbility()
    {
        var bauble = NamedCardFactory.Create("Conjurer's Bauble", _alice);
        bauble.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1);
    }

    [Fact]
    public void ConjurersBauble_Ability_HasTapAndSacrificeCosts_AndNoMana()
    {
        var bauble = NamedCardFactory.Create("Conjurer's Bauble", _alice);
        var ability = bauble.Abilities.OfType<ActivatedAbility>().Single();

        ability.Costs.OfType<ManaCostCost>()
            .Should().BeEmpty("the printed cost is {T} and a sacrifice");
        ability.Costs.OfType<AdditionalCost>()
            .Should().Contain(c => c.CostType == AdditionalCostType.Tap, "the {T} cost");
        ability.Costs.OfType<AdditionalCost>()
            .Should().Contain(c => c.CostType == AdditionalCostType.Sacrifice, "the sac cost");
    }

    [Fact]
    public void ConjurersBauble_Ability_HasSingleGraveyardTargetRequest()
    {
        var bauble = NamedCardFactory.Create("Conjurer's Bauble", _alice);
        var ability = bauble.Abilities.OfType<ActivatedAbility>().Single();

        ability.TargetRequests.Should().ContainSingle();
        var req = ability.TargetRequests[0];
        req.MinTargets.Should().Be(0);
        req.MaxTargets.Should().Be(1);
        req.Description.Should().Contain("graveyard");
    }
}

using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Liquimetal Coating, as built by <see cref="NamedCardFactory"/>: identity and the shape of its activation. What the
/// ability does is played in real games (OneTurnTypeChangeInAGameTests).
/// </summary>
public class LiquimetalCoatingTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void LiquimetalCoating_IsArtifact_AtCost3()
    {
        var coating = (Artifact)NamedCardFactory.Create("Liquimetal Coating", _alice);

        coating.Name.Should().Be("Liquimetal Coating");
        coating.ManaCost.Should().Be("{2}");
        coating.HasType(CardType.Artifact).Should().BeTrue();
        coating.HasSupertype(CardSupertype.Legendary).Should().BeFalse();
        coating.Owner.Should().BeSameAs(_alice);
        coating.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_LiquimetalCoating()
    {
        var card = NamedCardFactory.Create("Liquimetal Coating", _alice);

        card.Should().BeOfType<Artifact>();
        card.Name.Should().Be("Liquimetal Coating");
        card.HasType(CardType.Artifact).Should().BeTrue();
        card.Abilities.OfType<ActivatedAbility>().Should().HaveCount(1);
    }

    [Fact]
    public void LiquimetalCoating_AbilityShape_TapAndTargetPermanent()
    {
        var coating = (Artifact)NamedCardFactory.Create("Liquimetal Coating", _alice);

        var ability = coating.Abilities.OfType<ActivatedAbility>().Single();

        ability.Costs.OfType<ManaCostCost>().Should().BeEmpty(
            "the activation has no mana component — just {T}");
        ability.Costs.OfType<AdditionalCost>().Count(c => c.CostType == AdditionalCostType.Tap)
            .Should().Be(1);

        ability.TargetRequests.Should().HaveCount(1);
        ability.TargetRequests[0].MinTargets.Should().Be(1);
        ability.TargetRequests[0].MaxTargets.Should().Be(1);
        ability.TargetRequests[0].Description.Should().Contain("permanent");
    }
}

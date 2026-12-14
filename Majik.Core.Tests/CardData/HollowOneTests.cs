using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Players;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for <see cref="HollowOneFactory"/>.
///
/// Hollow One (Hour of Devotion, {5}):
///   Artifact Creature — Golem 4/4.
///   This spell costs {2} less to cast for each card you've cycled or
///   discarded this turn.
///
/// Identity, dispatch and the turn tallies' reset. What it costs after discards and cycles is
/// proved in real games (<c>DiscardHistoryCostModifiersInAGameTests</c>).
/// </summary>
public class HollowOneTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void HollowOne_Identity_ArtifactGolem_4_4_At_5()
    {
        var hollow = HollowOneFactory.Create(_alice);

        hollow.Name.Should().Be("Hollow One");
        hollow.ManaCost.Should().Be("{5}");
        hollow.HasType(CardType.Creature).Should().BeTrue();
        hollow.HasType(CardType.Artifact).Should().BeTrue(
            "Hollow One is an Artifact Creature — both types must read true");
        hollow.HasSubtype(CardSubtype.Golem).Should().BeTrue();
        hollow.BasePower.Should().Be(4);
        hollow.BaseToughness.Should().Be(4);
        hollow.Owner.Should().BeSameAs(_alice);
        hollow.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_HollowOne()
    {
        var card = NamedCardFactory.Create("Hollow One", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Hollow One");
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasType(CardType.Artifact).Should().BeTrue();
        card.HasSubtype(CardSubtype.Golem).Should().BeTrue();
        ((Creature)card).BasePower.Should().Be(4);
        ((Creature)card).BaseToughness.Should().Be(4);

        // Reducer ability attached.
        card.Abilities.OfType<CostModifierAbility>().Should().HaveCount(1);
    }

    [Fact]
    public void TurnState_Reset_ClearsCyclesAndDiscards()
    {
        var ts = new TurnState();
        ts.RecordCardCycled(_alice);
        ts.RecordCardDiscarded(_alice);
        ts.RecordCardDiscarded(_alice);

        ts.CyclesByPlayer(_alice).Should().Be(1);
        ts.DiscardsByPlayer(_alice).Should().Be(2);

        ts.Reset();

        ts.CyclesByPlayer(_alice).Should().Be(0);
        ts.DiscardsByPlayer(_alice).Should().Be(0);
    }
}

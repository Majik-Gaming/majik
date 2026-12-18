using FluentAssertions;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.Layers.LayerBoard;

namespace Majik.Core.Tests.Layers;

/// <summary>
/// "Creatures you control have total power 8 or greater" (CR 109.5, 208.1) reads the power of every creature you control
/// through the layers (#6545). A power change in the same sublayer is therefore one the condition depends on (CR 613.8a),
/// whichever effect is older, and a negative power takes from the sum (CR 107.1b).
/// </summary>
[Trait("Category", "LayerEngine")]
[Trait("Category", "Guard")]
public sealed class TotalPowerPositionsTests
{
    /// <summary>"This creature gets +2/+2 as long as creatures you control have total power 8 or greater."</summary>
    private static ObjectCharacteristics Brute => Creature("Formidable Brute", 2, 2)
        .WithAbilities(Static(Selector.SourceMatching(ObjectFilter.YouControlTotalPower(8)), Gets(2, 2)));

    /// <summary>"Creatures you control get +1/+1."</summary>
    private static ObjectCharacteristics Anthem => AnthemOfChampions;

    /// <summary>Matrix: the Brute asks the sum of the powers, and the anthem, in the same sublayer, changes the answer: the Brute depends
    /// on it (CR 613.8a), so the anthem applies first and the Brute is 5/5 whichever is older. By timestamp alone the older Brute would
    /// have asked 2 + 2 + 3 = 7 and stayed 2/2.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rule613_8a_TheSumWaitsForThePowerChangeInItsSublayer(bool bruteFirst)
    {
        var b = new LayerBoard();
        ObjectRef brute = default;
        if (bruteFirst) brute = b.Add(b.Alice, Brute);
        b.Add(b.Alice, Anthem);
        if (!bruteFirst) brute = b.Add(b.Alice, Brute);
        var bears = b.Add(b.Alice, GrizzlyBears);
        var giant = b.Add(b.Alice, Creature("Hill Giant", 3, 3));

        var view = b.Compute();

        view[bears].PowerToughness().Should().Be((3, 3));
        view[giant].PowerToughness().Should().Be((4, 4));
        view[brute].PowerToughness().Should().Be((5, 5), "3 + 4 + 3 is 10 once the anthem has applied");
    }

    [Fact]
    public void Rule613_8a_WithoutThePowerChangeTheSumIsBelowTheThreshold()
    {
        var b = new LayerBoard();
        var brute = b.Add(b.Alice, Brute);
        b.Add(b.Alice, GrizzlyBears);
        b.Add(b.Alice, Creature("Hill Giant", 3, 3));

        b.Compute()[brute].PowerToughness().Should().Be((2, 2), "2 + 2 + 3 is 7");
    }

    /// <summary>CR 107.1b: a creature with negative power takes from the total, which is 7 and not the 8 that a zero in its place
    /// would make; an opponent's creature and a noncreature add nothing.</summary>
    [Fact]
    public void Rule107_1b_ANegativePowerTakesFromTheTotalAndOnlyYourCreaturesCount()
    {
        var b = new LayerBoard();
        var brute = b.Add(b.Alice, Brute);
        b.Add(b.Alice, Creature("Hill Giant", 3, 3));
        b.Add(b.Alice, Creature("Ogre", 3, 3));
        var weak = b.Add(b.Alice, Creature("Hill Giant", 3, 3));
        b.Add(b.Bob, Creature("Opposing Giant", 9, 9));
        b.Add(b.Alice, Permanent("Skysovereign", CardType.Artifact) with { Power = 6, Toughness = 5 });
        b.Compute()[brute].PowerToughness().Should().Be((4, 4), "2 + 3 + 3 + 3 is 11");

        b.ResolveOn(b.Alice, weak, Gets(-4, 0));
        var view = b.Compute();
        view[weak].PowerToughness().Should().Be((-1, 3));
        view[brute].PowerToughness().Should().Be((2, 2), "2 + 3 + 3 - 1 is 7");
    }

    /// <summary>The legacy service reads a definition from the live game (<see cref="LiveDefinition"/>), and a filter it does not list is
    /// refused there: every filter whose answer reads a power has a case in each of its switches, so that the engine's view and the live
    /// game ask the same question (<c>PtEffectsAsDataTests</c> compares their answers).</summary>
    [Fact]
    public void EveryFilterThatReadsAPowerIsListedByTheLiveDefinition()
    {
        var checkedFilters = new List<string>();
        foreach (var row in CharacteristicSetGuardTests.Filters())
        {
            var filter = (ObjectFilter)row[1];
            if (!filter.Reads.HasFlag(CharacteristicSet.Power)) continue;
            LiveDefinition.Supports(filter).Should().BeTrue($"{row[0]} reads a power and the live game must be able to read it");
            checkedFilters.Add((string)row[0]);
        }

        checkedFilters.Should().Contain(["power at least", "power at most", "exact power and toughness", "you control total power"]);
        // The sum, like a power compared, asks nothing of the effect's source: "another" is the only thing it could be limited by.
        foreach (var leaf in new[] { ObjectFilter.PowerAtLeast(3), ObjectFilter.YouControlTotalPower(3) })
            LiveDefinition.LeavesTheSourceOut(ObjectFilter.Other & leaf).Should().BeTrue(leaf.ToString());
    }
}

using FluentAssertions;
using Majik.Bot.Combat;
using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>What the client's bot expects of a block once flanking and rampage have resolved (CR 702.23b, 702.25a).</summary>
public sealed class BlockKeywordForecastTests
{
    // CR 702.19b, 702.23b: a 6/4 with trample and rampage 2 is 8/6 behind two blockers, so 2 of its damage goes past them.
    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 2)]
    [InlineData(3, 1)]
    public void ATramplerWithRampageGetsThroughMoreBlockers(int blockers, int through)
    {
        using var game = new TestGame();
        var attacker = (Permanent)game.Place(game.Alice, "Craw Giant");
        var blocks = Enumerable.Range(0, blockers)
            .Select(_ => new BlockerDeclaration((Permanent)game.Place(game.Bob, "Hill Giant"), attacker)).ToArray();

        SurvivalBlocks.Through(attacker, blocks).Should().Be(through);
    }

    // The giant attacks a planeswalker, so letting both through leaves 3 life. A 6/1 that blocks the knight dies before damage.
    [Fact]
    public void EveryPlanOfOneCombatIsScoredAlike()
    {
        using var game = new TestGame();
        var knight = (Permanent)game.Place(game.Alice, "Benalish Cavalry");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        var blocker = (Permanent)game.Place(game.Bob, "Ball Lightning");
        BlockPlan[] plans = [BlockPlan.None, new([new(blocker, knight)])];

        BlockCombatEval.PickBest(plans, [knight, giant], 5, ArchetypeWeights.Default, new HashSet<Permanent> { knight })
            .Blockers.Should().BeEmpty();
    }

    [Fact]
    public void ACreatureWithoutThemCostsTheForecastNothing()
    {
        using var game = new TestGame();
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        BlockKeywordForecast.CanChangeCombat(bears).Should().BeFalse();

        AllocationMeasurement.MeasureBytes(() => { BlockKeywordForecast.CanChangeCombat(bears); }).RequireClean().Should().Be(0);
    }
}

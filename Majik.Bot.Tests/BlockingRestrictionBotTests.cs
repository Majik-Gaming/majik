using Majik.Bot.Combat;
using Majik.Bot.Diagnostics;
using Majik.Bot.Evaluation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class BlockingRestrictionBotTests
{
    [Theory]
    [InlineData("Grizzly Bears", "Craven Giant", false)]
    [InlineData("Grizzly Bears", "Cloud Elemental", false)]
    [InlineData("Slither Blade", "Grizzly Bears", false)]
    [InlineData("Grizzly Bears", "Grizzly Bears", true)]
    public void TheRawGreedyAndSearchBlocksRespectThePrintedRestriction(string attackerName, string blockerName, bool legal)
    {
        using var game = new TestGame(bob: new TestSeat(Life: 1));
        var attacker = (Permanent)game.Place(game.Alice, attackerName);
        var blocker = (Permanent)game.Place(game.Bob, blockerName);
        // Give each blocker a favorable trade, so the raw greedy plan would pick it if the pair were allowed.
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(blocker, 0, 2));
        var greedy = CombatPolicy.GreedyBlocks(game.Bob, [attacker], [blocker], null, [attacker]);
        Assert.Equal(legal, greedy.Blockers.Any());
        var candidates = BlockCombatEval.EnumeratePlans([attacker], [blocker]);
        Assert.Equal(legal, candidates.Any(plan => plan.Blockers.Count > 0));
    }

    [Fact]
    public void AMaximumOfOneStopsDoubleBlockChoicesAndTheBotStillBlocks()
    {
        using var game = new TestGame(bob: new TestSeat(Life: 1));
        var troll = (Permanent)game.Place(game.Alice, "Challenger Troll");
        Permanent[] blockers = [(Permanent)game.Place(game.Bob, "Wall of Omens"), (Permanent)game.Place(game.Bob, "Wall of Frost")];
        var request = new BlockRequest(game.Bob, [troll], blockers, game.Services.Effects);

        var candidates = BlockCombatEval.EnumeratePlans([troll], blockers, request);
        Assert.Equal(2, candidates.Count(plan => plan.Blockers.Count == 1));
        Assert.All(candidates, plan => Assert.Null(request.Check(plan)));
        Assert.All(BlockCombatEval.EnumeratePlans([troll], blockers), plan => Assert.InRange(plan.Blockers.Count, 0, 1));
        var chosen = new CombatPolicy(ArchetypeWeights.Default).PickBlockers(game.Context(game.Bob), game.Bob, [troll], blockers);
        Assert.Same(troll, Assert.Single(chosen.Blockers).Attacker);
        Assert.Null(request.Check(chosen));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AttackForecastsCountSlitherBladeAsUnblocked(bool table)
    {
        var losingSeat = new TestSeat(Life: 1);
        using var game = new TestGame(bob: losingSeat, carol: table ? new TestSeat() : null);
        var slither = (Permanent)game.Place(game.Alice, "Slither Blade");
        slither.ClearSummoningSickness();
        var blocker = (Permanent)game.Place(game.Bob, "Hill Giant");
        if (table) game.Place(game.Carol, "Hill Giant");
        var context = game.Context();
        var plan = table
            ? TableAttacks.Plan(context, game.Alice, [slither], ArchetypeWeights.Default,
                CombatSearch.DefaultWorkBudget, NullBotDecisionSink.Instance)
            : CombatSearch.FindBestAttackPlan(context, game.Alice, [slither], ArchetypeWeights.Default,
                CombatSearch.DefaultWorkBudget).plan;
        Assert.Same(game.Bob, Assert.Single(plan.Attackers).DefendingPlayerOrPlaneswalker);
        Assert.Same(slither, Assert.Single(plan.Attackers).Attacker);
        Assert.Empty(BlockCombatEval.EnumeratePlans([slither], [blocker]).SelectMany(p => p.Blockers));
    }
}

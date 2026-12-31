using Majik.Bot.Combat;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class WatchedDamageForecastTests
{
    [Fact]
    public void TheBlockersGrowthIsIncludedInTheDoubledAssignment()
    {
        using var game = new TestGame();
        var attacker = game.Place(game.Alice, new Creature("Attacker", "{3}", 3, 10));
        var blocker = (Permanent)game.Place(game.Bob, "Giant Badger");
        game.Place(game.Bob, "Gratuitous Violence");
        game.Place(game.Bob, "Repercussion");

        var duel = BlockKeywordForecast.ForPair(attacker, blocker);

        Assert.Equal(4, duel.BlockAssigned(blocker));
        Assert.Equal(8, duel.BlockDamage(blocker));
    }

    [Fact]
    public void RepercussionUsesTheArrivingAmountAfterDoubling()
    {
        using var game = new TestGame();
        var attacker = game.Place(game.Alice, new Creature("Attacker", "{3}", 0, 8));
        var blocker = game.Place(game.Bob, new Creature("Blocker", "{1}", 1, 6));
        game.Place(game.Bob, "Gratuitous Violence");
        game.Place(game.Bob, "Repercussion");
        var plan = new BlockPlan([new BlockerDeclaration(blocker, attacker)]);
        var arriving = 0;
        var lifeCost = 0;

        BlockCombatEval.ProjectDamage(plan, [attacker], recordWatchedCost: cost => lifeCost += cost.Life,
            recordDamage: (_, recipient, amount) =>
            {
                if (recipient == attacker) arriving += amount;
            });

        Assert.Equal(2, arriving);
        Assert.Equal(2, lifeCost);
    }

    // CR 120.4b, 603.2c. Every creature dealt damage is destroyed, whatever its toughness; first strike destroys it first.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TheForecastCountsCreaturesTheTriggerDestroys(bool firstStrike, bool attackerDies)
    {
        using var game = new TestGame();
        var attacker = game.Place(game.Alice, new Creature("Attacker", "{1}", 1, 7));
        if (firstStrike) attacker.AddAbility(new Majik.Core.Abilities.KeywordAbility("First strike", attacker, game.Alice));
        var blocker = game.Place(game.Bob, new Creature("Blocker", "{6}", 1, 6));
        var plan = new BlockPlan([new BlockerDeclaration(blocker, attacker)]);
        Assert.Equal((0, 0d, 0d), BlockCombatEval.ProjectDamage(plan, [attacker]));

        game.Place(game.Bob, "Death Pits of Rath");
        var (through, attackersLost, blockersLost) = BlockCombatEval.ProjectDamage(plan, [attacker]);
        Assert.Equal(0, through);
        Assert.True(blockersLost > 0);
        Assert.Equal(attackerDies, attackersLost > 0);
    }
}

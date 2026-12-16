using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 506.5, 508.1c — a bot with a creature that can't attack alone picks among the attacks it can make,
/// instead of picking a lone one and losing the whole attack to the repair (#6262).</summary>
public sealed class CompanionAttackBotTests
{
    private static Permanent Put(TestGame game, Player player, string name)
    {
        var card = (Permanent)game.Place(player, name);
        card.ClearSummoningSickness();
        return card;
    }

    private static async Task<CombatPlan> Attack(TestGame game, params Permanent[] eligible)
    {
        var request = new AttackRequest(game.Alice, eligible, game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 6262));
        var plan = await bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), eligible);
        Assert.Null(request.Check(plan));
        return plan;
    }

    [Theory]
    [InlineData("Hill Giant")]
    [InlineData("Giant Spider")]
    public async Task TheBotSendsCompanyWhenTheLoneAttackItLikesBestIsIllegal(string blocker)
    {
        using var game = new TestGame();
        var restricted = Put(game, game.Alice, "Bonded Horncrest");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        Put(game, game.Bob, blocker);

        // The same board without the restriction: the 5/5 goes alone.
        var free = Put(game, game.Alice, "Craven Hulk");
        game.Services.Effects.Register(Majik.Core.Effects.PtEffects.PumpUntilEndOfTurn(free, 1, 1));
        Assert.Same(free, Assert.Single((await Attack(game, free, bears)).Attackers).Attacker);

        var plan = await Attack(game, restricted, bears);
        Assert.Equal([restricted, bears], plan.Attackers.Select(a => a.Attacker));
    }

    [Fact]
    public async Task WithNoCompanyItStaysHome()
    {
        using var game = new TestGame();
        Assert.Empty((await Attack(game, Put(game, game.Alice, "Bonded Horncrest"))).Attackers);
    }

    [Fact]
    public async Task AtATableALoneKillerTakesTheSmallestCreatureAlong()
    {
        using var game = new TestGame(bob: new TestSeat(Life: 5), carol: new TestSeat());
        var restricted = Put(game, game.Alice, "Bonded Horncrest");
        var giant = Put(game, game.Alice, "Hill Giant");
        var elves = Put(game, game.Alice, "Llanowar Elves");
        // Nothing but the kill is worth attacking for.
        for (var i = 0; i < 3; i++) Put(game, game.Carol, "Craw Wurm");

        var plan = await Attack(game, restricted, giant, elves);

        Assert.Equal([restricted, elves], plan.Attackers.Select(a => a.Attacker));
        Assert.All(plan.Attackers, a => Assert.Same(game.Bob, a.DefendingPlayerOrPlaneswalker));
    }

    [Fact]
    public async Task AtATableACreatureAttackingSomeoneElseIsCompany()
    {
        using var game = new TestGame(bob: new TestSeat(Life: 3), carol: new TestSeat());
        var giant = Put(game, game.Alice, "Hill Giant");
        var restricted = Put(game, game.Alice, "Jackal Familiar");
        Put(game, game.Bob, "Wall of Wood");
        game.Services.Effects.Register(Majik.Core.Effects.AbilityEffects.Grant(giant, "Flying"));

        var plan = await Attack(game, giant, restricted);

        Assert.Equal([(giant, game.Bob), (restricted, game.Carol)],
            plan.Attackers.Select(a => (a.Attacker, (Player)a.DefendingPlayerOrPlaneswalker)));
    }
}

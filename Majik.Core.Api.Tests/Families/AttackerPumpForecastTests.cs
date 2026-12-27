using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.AttackerPumpInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What both bots expect of a bonus each attacker gets (CR 508.3a), as its controller and as the player attacked.</summary>
public sealed class AttackerPumpForecastTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ALethalAttackIsMadeIntoABlockerThatWins(int seats, bool clientBot)
    {
        using var game = Table(seats);
        PutSource(game, game.Alice, Fixed);
        var attackers = Warriors(game, game.Alice, 3);
        Sized(game, game.Bob, 7, 7);
        game.Bob.LifeTotal = 6;

        var plan = await AskAsync(game, clientBot, attackers);

        Assert.Equal(3, plan.Attackers.Count(attack => attack.DefendingPlayerOrPlaneswalker == game.Bob));
    }

    [Fact]
    public async Task OneCreatureThatWinsDoesNotKeepAWholeAttackAtHome()
    {
        using var game = Table(2);
        PutSource(game, game.Alice, Fixed);
        var attackers = Warriors(game, game.Alice, 4);
        Sized(game, game.Bob, 7, 7);
        Sized(game, game.Bob, 1, 1);
        game.Bob.LifeTotal = 100;

        Assert.Equal(4, (await AskAsync(game, clientBot: false, attackers)).Attackers.Count);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task BlockersStayHomeForTheBonusOfAnOpponent(int seats, bool clientBot)
    {
        using var game = Table(seats);
        var attackers = Warriors(game, game.Alice, 3);
        var theirs = Warriors(game, game.Bob, 5);
        // At a table they are tapped, so that the attack on them is open. They untap first (CR 502.3).
        if (seats > 2) foreach (var creature in theirs) creature.Tap();
        Assert.Equal(3, (await AskAsync(game, clientBot, attackers)).Attackers.Count);
        Assert.False(OpponentThreat.CanWinSoon(game.Alice, game.Bob));

        var source = PutSource(game, game.Bob, Shared);
        Assert.True(OpponentThreat.CanWinSoon(game.Alice, game.Bob));
        Assert.True((await AskAsync(game, clientBot, attackers)).Attackers.Count < 3);

        // An enchantment without its ability gives nothing (CR 613.1f).
        game.Services.Effects.Register(AbilityEffects.LoseAll(source));
        Assert.False(OpponentThreat.CanWinSoon(game.Alice, game.Bob));
        Assert.Equal(3, (await AskAsync(game, clientBot, attackers)).Attackers.Count);
    }

    [Fact]
    public async Task TheClientBotFinishesTheOpponentTheBonusKills()
    {
        using var game = Table(4);
        var attackers = Warriors(game, game.Alice, 5);
        // Tapped now, and enough to kill the bot on the way back unless it keeps its creatures home.
        for (var i = 0; i < 4; i++) Sized(game, game.Bob, 6, 6).Tap();
        Sized(game, game.Bob, 6, 6);
        game.Bob.LifeTotal = 20;

        Assert.True((await AskAsync(game, clientBot: true, attackers)).Attackers.Count < 5);
        PutSource(game, game.Alice, Shared);
        var plan = await AskAsync(game, clientBot: true, attackers);

        Assert.Equal(5, plan.Attackers.Count(attack => attack.DefendingPlayerOrPlaneswalker == game.Bob));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothPrintedCardsAddUpAndLastUntilCleanup(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Shared Animosity");
        game.Place(game.Alice, "Fervent Charge");
        var (first, second) = (Put(game, game.Alice, CardSubtype.Warrior), Put(game, game.Alice, CardSubtype.Warrior));
        var typeless = Put(game, game.Alice, CardSubtype.Warrior);
        first.Counters.Add(CounterType.PlusOnePlusOne, 1);
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Players[^1]), new(typeless, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Equal(6, game.Services.Stack.GetAll().Count());
            game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(typeless));
            return PriorityAction.Pass;
        });
        var seen = 0;
        foreach (var step in new[] { StepStateType.DeclareBlockers, StepStateType.PostCombatMain, StepStateType.End })
            script.QueuePriorityAt(step, _ =>
            {
                seen++;
                Size(first, 4, 3);
                Size(second, 3, 2);
                Size(typeless, 2, 2);
                return PriorityAction.Pass;
            });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(3, seen);
        Size(first, 1, 1);
        Size(second, 0);
    }

    private static Permanent[] Warriors(TestGame game, Player player, int count) =>
        [.. Enumerable.Range(0, count).Select(_ => Put(game, player, CardSubtype.Warrior))];

    private static Permanent Sized(TestGame game, Player player, int power, int toughness)
    {
        var creature = Put(game, player, CardSubtype.Dinosaur);
        game.Services.Effects.Register(PtEffects.BecomesPt(creature, power, toughness));
        return creature;
    }

    private static Task<CombatPlan> AskAsync(TestGame game, bool clientBot, Permanent[] eligible)
    {
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetTurn(game.Alice);
        var request = new AttackRequest(game.Alice, eligible, game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        return bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible);
    }
}

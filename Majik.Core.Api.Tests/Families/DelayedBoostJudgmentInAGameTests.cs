using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Rules;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What both bots give up for a boost that costs the creature at the next end step (CR 508, 509.1, 603.7).</summary>
public sealed class DelayedBoostJudgmentInAGameTests
{
    public static TheoryData<bool, int> Seats => new() { { false, 2 }, { true, 2 }, { false, 4 }, { true, 4 } };

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task NoCreatureIsGivenUpForAnAttackThatWinsWithoutIt(bool client, int seats)
    {
        using var game = Table.New(deck: ["Forest"], atLeast: seats);
        Ready(game, game.Alice, "Mogg Cannon");
        var ground = Ready(game, game.Alice, "Hill Giant");
        var flier = Ready(game, game.Alice, "Air Elemental");
        Ready(game, game.Bob, "Grizzly Bears");
        Attack(game, life: 4, ground, flier);

        Assert.Null(await Use(game, Bot(game, client)));
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task AFlierCompletesTheWinOfAnotherOne(bool client, int seats)
    {
        using var game = Table.New(deck: ["Forest"], atLeast: seats);
        Ready(game, game.Alice, "Mogg Cannon");
        var ground = Ready(game, game.Alice, "Hill Giant");
        var flier = Ready(game, game.Alice, "Air Elemental");
        Ready(game, game.Bob, "Grizzly Bears");
        Attack(game, life: 8, ground, flier);

        Assert.Same(ground, await Use(game, Bot(game, client)));
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task OneOfTwoSourcesIsUsedAndOnTheLeastValuableCreature(bool client, int seats)
    {
        using var game = Table.New(deck: ["Forest"], atLeast: seats);
        Ready(game, game.Alice, "Mogg Cannon");
        Ready(game, game.Alice, "Mogg Cannon");
        var giant = Ready(game, game.Alice, "Hill Giant");
        var piker = Ready(game, game.Alice, "Goblin Piker");
        Ready(game, game.Bob, "Grizzly Bears");
        Attack(game, life: 3, giant, piker);
        var bot = Bot(game, client);

        Assert.Same(piker, await Use(game, bot));
        Assert.Null(await Use(game, bot));
        await game.ResolveAsync();
        Assert.Null(await Use(game, bot));
        Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ACreatureThatIsSacrificedAnywayIsBoostedAgainForDamage(bool client, int seats)
    {
        using var game = Table.New(deck: ["Forest"], atLeast: seats);
        var salamander = Ready(game, game.Alice, "Pyric Salamander");
        Attack(game, life: 20, salamander);
        LiveAttack.NoBlocks(game.Alice);
        game.SetTurn(game.Alice, StepStateType.DeclareBlockers, turn: 3);
        Ready(game, game.Alice, "Mountain");
        var bot = Bot(game, client);
        Assert.Null(await Use(game, bot));

        game.AddMana(game.Alice, "R");
        game.SetAgent(game.Alice, new ScriptedAgent { PlainAnswers = true });
        Assert.True(await game.ActivateAsync(game.Alice, salamander.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();
        game.SetAgent(game.Alice, bot);
        Assert.Same(salamander, await Use(game, bot));
    }

    [Theory]
    [MemberData(nameof(Seats))]
    public async Task ACommanderIsBoostedForItsLastPointOfDamage(bool client, int seats)
    {
        // CR 704.6c: the life total doesn't matter.
        var seat = new TestSeat(Life: 40, Deck: ["Forest"], Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat,
            seats > 2 ? seat : null, dave: seats > 2 ? seat : null, format: GameFormat.Commander);
        Ready(game, game.Alice, "Mogg Cannon");
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        game.MoveOntoBattlefield(game.Alice, commander);
        commander.ClearSummoningSickness();
        using (game.Game.EnterScope()) game.Game.Commanders.NoteCombatDamage(commander, game.Bob, 18);
        Attack(game, life: 40, commander);

        Assert.Same(commander, await Use(game, Bot(game, client)));
    }

    // Each candidate costs a forecast of its own fight. Playing the whole combat for each of them costs sixteen times as
    // much for four times as many creatures.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCostGrowsWithTheBoard(bool client)
    {
        AllocationMeasurement.Samples Measure(int pairs)
        {
            using var game = Table.New(deck: ["Forest"], atLeast: 4);
            Ready(game, game.Alice, "Mogg Cannon");
            var own = Enumerable.Range(0, pairs).Select(_ => Ready(game, game.Alice, "Hill Giant")).ToArray();
            var blockers = Enumerable.Range(0, pairs).Select(_ => Ready(game, game.Bob, "Grizzly Bears")).ToArray();
            Attack(game, life: 1000, own);
            for (var i = 0; i < pairs; i++) LiveAttack.Block(blockers[i], own[i]);
            game.SetTurn(game.Alice, StepStateType.DeclareBlockers, turn: 3);
            var bot = Bot(game, client);
            using var scope = game.Game.EnterScope();
            return AllocationMeasurement.MeasureBytes(() =>
                Assert.IsType<PriorityAction.PassAction>(bot.ChoosePriorityActionAsync(game.Context(game.Alice)).GetAwaiter().GetResult()));
        }

        var small = Measure(10).ForGrowthBaseline();
        Measure(40).AtMost(small * 5, $"80 creatures, where 20 take {small:N0} bytes");
    }

    private static IPlayerAgent Bot(TestGame game, bool client)
    {
        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 7633, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return bot;
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static void Attack(TestGame game, int life, params Permanent[] attackers)
    {
        using var scope = game.Game.EnterScope();
        game.Bob.SetLifeTotal(life);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers, turn: 3);
        LiveAttack.Declare(game.Alice, game.Bob, attackers);
    }

    /// <summary>The creature the bot boosts, now with its ability on the stack; null when it passes.</summary>
    private static async Task<Permanent?> Use(TestGame game, IPlayerAgent bot)
    {
        using var scope = game.Game.EnterScope();
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (action is PriorityAction.PassAction) return null;
        var ability = Assert.IsType<ActivatedAbility>(Assert.IsType<PriorityAction.ActivateAbility>(action).Ability);
        Assert.True(await game.ActAsync(game.Alice, action));
        return (Permanent)(Majik.Core.Stack.OntoTheStack.TargetsOf(ability).SingleOrDefault() ?? ability.Source);
    }
}

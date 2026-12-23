using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// How a bot uses the station ability (CR 702.184a): which creature it taps, when it does, and when it stops. The ship
/// is a test definition: station, 2+ vigilance, 5+ flying and a 4/4 creature.
/// </summary>
public sealed class StationBotInAGameTests
{
    private static CardDefinition Ship() => CardDefinition.Artifact("Station Bot Fixture", "{2}")
        .WithSubtypes(CardSubtype.Spacecraft)
        .WithStation()
        .WithStationSymbol(2, null, new AbilityDef.Keyword("Vigilance"))
        .WithStationSymbol(5, new StationCreature(4, 4), new AbilityDef.Keyword("Flying"))
        .Build();

    private static Permanent PlaceShip(TestGame game, int counters = 0, bool arrivedThisTurn = false)
    {
        var built = (Permanent)DefinitionBuild.Build(Ship(), game.Alice);
        var ship = arrivedThisTurn ? game.Enter(game.Alice, built) : game.Place(game.Alice, built);
        if (!arrivedThisTurn) ship.ClearSummoningSickness();
        if (counters > 0) ship.Counters.Add(CounterType.Charge, counters);
        return ship;
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var creature = (Permanent)game.Place(player, name);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static Permanent Arrived(TestGame game, string name) => (Permanent)game.Enter(game.Alice, name);

    // The bot takes every action it wants in one main phase of its turn; what it activates resolves before the next.
    private static async Task<int> MainPhase(TestGame game, StepStateType step, HeuristicBotAgent? bot = null)
    {
        bot ??= new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice, step, turn: 3);
        for (var actions = 0; actions < 20; actions++)
        {
            var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
            if (action is PriorityAction.PassAction) return actions;
            (await game.ActAsync(game.Alice, action)).Should().BeTrue("the bot proposes only what the game accepts");
            await game.ResolveAsync();
        }

        throw new InvalidOperationException("The bot did not pass.");
    }

    private static int Charge(Permanent ship) => ship.Counters.Count(CounterType.Charge);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule702_184a_BeforeCombatOnlyACreatureThatCannotAttackPays(int seats)
    {
        using var _ = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var ship = PlaceShip(game, arrivedThisTurn: true);
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        var giant = Arrived(game, "Hill Giant");

        await MainPhase(game, StepStateType.PreCombatMain);

        giant.IsTapped.Should().BeTrue();
        bears.IsTapped.Should().BeFalse("it can attack");
        Charge(ship).Should().Be(3);
    }

    [Fact]
    public async Task BeforeCombatAnAttackerDoesNotPayAndAfterCombatItDoes()
    {
        using var game = new TestGame();
        var ship = PlaceShip(game);
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        var bot = new HeuristicBotAgent();

        (await MainPhase(game, StepStateType.PreCombatMain, bot)).Should().Be(0);
        bears.IsTapped.Should().BeFalse();

        await MainPhase(game, StepStateType.PostCombatMain, bot);
        bears.IsTapped.Should().BeTrue();
        Charge(ship).Should().Be(2);
    }

    [Fact]
    public async Task BeforeCombatAnAttackerPaysWhenTheShipAttacksWithAtLeastAsMuchPower()
    {
        using var game = new TestGame();
        var ship = PlaceShip(game, counters: 2);
        var giant = Ready(game, game.Alice, "Hill Giant");

        await MainPhase(game, StepStateType.PreCombatMain);

        giant.IsTapped.Should().BeTrue("the ship becomes a 4/4 that can attack now");
        ship.IsEffectivelyCreature().Should().BeTrue();
    }

    [Theory]
    [InlineData("Craw Wurm", 2, false)] // 6 power for a 4/4
    [InlineData("Hill Giant", 1, false)] // 1 + 3 does not reach 5
    [InlineData("Hill Giant", 2, true)] // the ship arrived this turn and cannot attack
    public async Task BeforeCombatAnAttackerDoesNotPayForAWorseAttack(string creature, int counters, bool arrived)
    {
        using var game = new TestGame();
        var ship = PlaceShip(game, counters, arrived);
        var attacker = Ready(game, game.Alice, creature);

        (await MainPhase(game, StepStateType.PreCombatMain)).Should().Be(0);

        attacker.IsTapped.Should().BeFalse();
        Charge(ship).Should().Be(counters);
    }

    [Fact]
    public async Task ItPaysWithTheWeakestCreatureThatReachesTheNextSymbol()
    {
        using var game = new TestGame();
        var ship = PlaceShip(game);
        var memnite = Arrived(game, "Memnite");
        var bears = Arrived(game, "Grizzly Bears");
        var giant = Arrived(game, "Hill Giant");

        await MainPhase(game, StepStateType.PreCombatMain);

        // Bears reaches 2. The next symbol is 5, three more: the Giant reaches it.
        bears.IsTapped.Should().BeTrue();
        giant.IsTapped.Should().BeTrue();
        memnite.IsTapped.Should().BeFalse("no symbol is left");
        Charge(ship).Should().Be(5);
    }

    [Fact]
    public async Task WhenNoCreatureReachesTheNextSymbolItPaysWithTheStrongestAndGoesOn()
    {
        using var game = new TestGame();
        var ship = PlaceShip(game, counters: 2);
        var memnite = Arrived(game, "Memnite");
        var bears = Arrived(game, "Grizzly Bears");

        await MainPhase(game, StepStateType.PreCombatMain);

        bears.IsTapped.Should().BeTrue("2 + 2 does not reach 5, so the strongest goes first");
        memnite.IsTapped.Should().BeTrue("then 1 more does");
        Charge(ship).Should().Be(5);
    }

    [Fact]
    public async Task ItDoesNotStationAShipWithEverySymbolReached()
    {
        using var game = new TestGame();
        var ship = PlaceShip(game, counters: 5);
        var bears = Arrived(game, "Grizzly Bears");

        await MainPhase(game, StepStateType.PostCombatMain);

        bears.IsTapped.Should().BeFalse();
        Charge(ship).Should().Be(5);
    }

    [Fact]
    public async Task ItDoesNotTapACreatureWithNoPower()
    {
        using var game = new TestGame();
        PlaceShip(game);
        var wall = Arrived(game, "Ornithopter");

        (await MainPhase(game, StepStateType.PostCombatMain)).Should().Be(0);
        wall.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(StepStateType.PreCombatMain)]
    [InlineData(StepStateType.PostCombatMain)]
    public async Task ItKeepsTheBlockerItNeedsToStayAlive(StepStateType step)
    {
        using var game = new TestGame();
        var ship = PlaceShip(game);
        game.Alice.LoseLife(17);
        Ready(game, game.Bob, "Hill Giant");
        var bears = step == StepStateType.PreCombatMain ? Arrived(game, "Grizzly Bears") : Ready(game, game.Alice, "Grizzly Bears");

        (await MainPhase(game, step)).Should().Be(0);

        bears.IsTapped.Should().BeFalse("without it the Giant is lethal");
        Charge(ship).Should().Be(0);
    }

    [Fact]
    public async Task ItPaysWithACreatureItDoesNotNeedToBlock()
    {
        using var game = new TestGame();
        PlaceShip(game);
        game.Alice.LoseLife(17);
        Ready(game, game.Bob, "Hill Giant");
        var bears = Ready(game, game.Alice, "Grizzly Bears");
        var giant = Ready(game, game.Alice, "Hill Giant");

        await MainPhase(game, StepStateType.PostCombatMain);

        new[] { bears, giant }.Count(c => c.IsTapped).Should().Be(1, "one creature stays to block");
    }

    [Fact]
    public async Task WithSeveralOpponentsABlockerStopsAnAttackerInEachOfTheirTurns()
    {
        using var game = new TestGame(new TestSeat(), new TestSeat(), carol: new TestSeat(), dave: new TestSeat());
        var ship = PlaceShip(game);
        game.Alice.LoseLife(14);
        foreach (var opponent in game.Players.Where(p => p != game.Alice)) Ready(game, opponent, "Hill Giant");
        var bears = Ready(game, game.Alice, "Grizzly Bears");

        (await MainPhase(game, StepStateType.PostCombatMain)).Should().Be(0);

        bears.IsTapped.Should().BeFalse("it can block one Giant in each opponent's turn, and 9 damage is lethal");
        Charge(ship).Should().Be(0);
    }

    [Fact]
    public async Task WithSeveralOpponentsABlockerThatDiesIsMissedInTheNextOpponentsTurn()
    {
        using var game = new TestGame(new TestSeat(), new TestSeat(), carol: new TestSeat());
        var ship = PlaceShip(game);
        game.Alice.LoseLife(17);
        foreach (var opponent in game.Players.Where(p => p != game.Alice)) Ready(game, opponent, "Hill Giant");
        Ready(game, game.Alice, "Grizzly Bears");
        Ready(game, game.Alice, "Grizzly Bears");

        (await MainPhase(game, StepStateType.PostCombatMain)).Should().Be(0);

        Charge(ship).Should().Be(0, "each Giant is lethal and each Bears may block only once");
    }
}

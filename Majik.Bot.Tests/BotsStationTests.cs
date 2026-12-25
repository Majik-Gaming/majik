using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 702.184a — the client's bot stations with the creature the shared policy names, and seeded games with a
/// station card go on. The card is a test definition under a pool card's name: station, 2+ vigilance, 5+ flying and a
/// 4/4 creature.</summary>
[Trait("NotAGuard", "plays its own games")]
public sealed class BotsStationTests
{
    // An implemented artifact with no line in common: the game offers a cast only of an implemented card.
    private const string Host = "Mind Stone";

    private static readonly Dictionary<string, CardDefinition> Definitions = new(StringComparer.Ordinal)
    {
        [Host] = CardDefinition.Artifact(Host, "{2}")
            .WithSubtypes(CardSubtype.Spacecraft)
            .WithStation()
            .WithStationSymbol(2, null, new AbilityDef.Keyword("Vigilance"))
            .WithStationSymbol(5, new StationCreature(4, 4), new AbilityDef.Keyword("Flying"))
            .Build(),
    };

    // The heuristic bot and the search bot: the search branches only on what the shared policy lets it see.
    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task TheBotBeforeCombatPaysOnlyWithACreatureThatCannotAttack(string strategy)
    {
        using var game = new TestGame(definitions: Definitions);
        var you = game.Alice;
        // It arrived this turn, so it cannot attack in the place of a creature that pays.
        var ship = (Permanent)game.Enter(you, Host);
        var attacker = (Permanent)game.Place(you, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        var arrived = (Permanent)game.Enter(you, "Hill Giant");
        var bot = BotSeat.Create(you, "Default", 1, strategy);
        game.SetAgent(you, bot);
        game.SetTurn(you, StepStateType.PreCombatMain, turn: 3);

        for (var actions = 0; actions < 10; actions++)
        {
            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            if (action is Core.Players.Agents.PriorityAction.PassAction) break;
            (await game.ActAsync(you, action)).Should().BeTrue();
            await game.ResolveAsync();
        }

        attacker.IsTapped.Should().BeFalse();
        // The search may pass for a turn; the heuristic bot stations.
        if (strategy == "heuristic") arrived.IsTapped.Should().BeTrue();
        ship.Counters.Count(CounterType.Charge).Should().Be(arrived.IsTapped ? 3 : 0);
    }

    [Fact]
    public async Task TheClientsBotStationsAgainInTheSameTurnUntilNoSymbolIsLeft()
    {
        using var game = new TestGame(definitions: Definitions);
        var you = game.Alice;
        var ship = (Permanent)game.Place(you, Host);
        var creatures = new[] { "Grizzly Bears", "Hill Giant", "Memnite" }
            .Select(name => (Permanent)game.Enter(you, name)).ToList();
        var bot = BotSeat.Create(you, "Default", 1, "heuristic");
        game.SetAgent(you, bot);
        game.SetTurn(you, StepStateType.PreCombatMain, turn: 3);

        var passed = false;
        for (var actions = 0; actions < 10 && !passed; actions++)
        {
            var action = await bot.ChoosePriorityActionAsync(game.Context(you));
            passed = action is Core.Players.Agents.PriorityAction.PassAction;
            if (passed) break;
            (await game.ActAsync(you, action)).Should().BeTrue();
            await game.ResolveAsync();
        }

        passed.Should().BeTrue("it stops when every symbol is reached");
        ship.Counters.Count(CounterType.Charge).Should().Be(5, "Grizzly Bears reaches 2, then Hill Giant reaches 5");
        creatures.Select(c => c.IsTapped).Should().Equal(true, true, false);
    }

    [Theory]
    [InlineData("heuristic", 2, 1)]
    [InlineData("heuristic", 4, 2)]
    [InlineData("mcts", 2, 3)]
    [InlineData("frozen-fb1", 2, 4)]
    public async Task BotGamesWithAStationCard_ReachTheirLastTurn(string strategy, int seats, int seed)
    {
        string[] block = ["Forest", Host, "Grizzly Bears", "Forest", "Hill Giant", "Mountain", Host, "Forest",
            "Memnite", "Mountain"];
        var deck = Enumerable.Range(0, 4)
            .SelectMany(i => block.Skip((seed + i) % block.Length).Concat(block.Take((seed + i) % block.Length))).ToArray();
        var seat = new TestSeat(Life: 40, Deck: deck);
        using var game = seats == 2
            ? new TestGame(alice: seat, bob: seat, seed: seed, definitions: Definitions)
            : new TestGame(alice: seat, bob: seat, carol: seat, dave: seat, seed: seed, definitions: Definitions);
        foreach (var player in game.Players) game.SetAgent(player, BotSeat.Create(player, "Default", seed, strategy));
        var stationed = 0;
        game.Services.EventBus.Subscribe<Core.Events.CounterAddedEvent>(e =>
        {
            if (e.CounterType == CounterType.Charge) stationed++;
        });

        // The search takes seconds for each turn: enough turns to have a ship and a creature that can pay.
        (await game.PlayFromStartAsync(game.Alice, turns: strategy == "mcts" ? 6 : 14)).Should().NotBeNull();

        if (strategy != "mcts") stationed.Should().BeGreaterThan(0);
    }
    // The printed cards, with no test definition.
    [Theory]
    [InlineData("heuristic", 2, 1)]
    [InlineData("heuristic", 4, 2)]
    [InlineData("mcts", 2, 3)]
    public async Task BotGamesWithPrintedStationCards_ReachTheirLastTurn(string strategy, int seats, int seed)
    {
        string[] block = ["Plains", "Lumen-Class Frigate", "Savannah Lions", "Mountain", "Wedgelight Rammer",
            "Plains", "Hill Giant", "Galvanizing Sawship", "Mountain", "Memnite"];
        var deck = Enumerable.Range(0, 4)
            .SelectMany(i => block.Skip((seed + i) % block.Length).Concat(block.Take((seed + i) % block.Length))).ToArray();
        var seat = new TestSeat(Life: 40, Deck: deck);
        using var game = seats == 2
            ? new TestGame(alice: seat, bob: seat, seed: seed, playersGame: true)
            : new TestGame(alice: seat, bob: seat, carol: seat, dave: seat, seed: seed, playersGame: true);
        foreach (var player in game.Players) game.SetAgent(player, BotSeat.Create(player, "Default", seed, strategy));
        var stationed = 0;
        game.Services.EventBus.Subscribe<Core.Events.CounterAddedEvent>(e =>
        {
            if (e.CounterType == CounterType.Charge) stationed++;
        });

        (await game.PlayFromStartAsync(game.Alice, turns: strategy == "mcts" ? 6 : 16)).Should().NotBeNull();

        if (strategy != "mcts") stationed.Should().BeGreaterThan(0);
    }

}

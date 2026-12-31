using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Both bots take the mode of a triggered ability that helps them, and the target it is meant for.
/// The boards are the ones where a mode does nothing or hurts its own controller.</summary>
public sealed class ModalTriggerBotChoiceTests
{
    private static readonly (string Board, string Card, int Mode, string? Target, Action<TestGame> Arrange)[] Boards =
    [
        ("blink a creature with an entry ability, not a token or one with counters", "Charming Prince", 2, "Elvish Visionary", game =>
        {
            Own(game, "Craw Wurm").MarkAsToken();
            Own(game, "Craw Wurm").Counters.Add(CounterType.PlusOnePlusOne, 5);
            Own(game, "Elvish Visionary");
        }),
        ("a lone token is not exiled for good", "Charming Prince", 1, null, game => Own(game, "Craw Wurm").MarkAsToken()),
        ("a stolen creature is taken back", "Charming Prince", 2, "Craw Wurm", game =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(Own(game, "Craw Wurm"), game.Bob));
            Own(game, "Serra Angel");
        }),
        ("its own graveyard is kept", "Dominion Assault Force", 1, null, game => game.Place(game.Alice, "Craw Wurm", ZoneType.Graveyard)),
        ("nothing in the graveyard, nothing to shrink by", "Yuriko, Hope from the Shadows", 1, null, game => Own(game, "Craw Wurm")),
        ("poison is proliferated", "Pollenbright Druid", 1, null, game =>
        {
            foreach (var player in game.Players.Skip(1)) player.AddPoisonCounters(9);
            Own(game, "Grizzly Bears");
        }),
        ("its own artifact is kept", "Knight of Autumn", 0, null, game => Own(game, "Sol Ring")),
        ("the last cards are kept", "Aether Channeler", 0, null, game => EmptyLibrary(game)),
        ("an empty library wins with Laboratory Maniac", "Aether Channeler", 2, null, game =>
        {
            Own(game, "Laboratory Maniac");
            EmptyLibrary(game);
        }),
    ];

    public static TheoryData<string, bool, int> Rows()
    {
        var rows = new TheoryData<string, bool, int>();
        foreach (var board in Boards)
            foreach (var heuristic in new[] { true, false })
                foreach (var seats in new[] { 2, 4 }) rows.Add(board.Board, heuristic, seats);
        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task ABotTakesTheModeThatHelpsIt(string board, bool heuristic, int seats)
    {
        var (_, card, mode, target, arrange) = Boards.Single(row => row.Board == board);
        using var game = Table(seats, heuristic);
        arrange(game);
        game.SetTurn(game.Alice);
        var log = Attach(game);
        await game.EnterAsync(game.Alice, card);
        await game.ResolveAsync();

        Assert.Equal([mode], Mode(log));
        if (target is not null) Assert.Equal([target], Targets(log));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task EtherwroughtPageTakesTheLastLife(bool heuristic, int seats)
    {
        using var game = Table(seats, heuristic);
        Own(game, "Etherwrought Page");
        foreach (var player in game.Players.Skip(1)) player.LoseLife(19);
        game.SetTurn(game.Alice);
        var log = Attach(game);
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal([2], Mode(log));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    public async Task DreamshackleGeistHoldsACreatureThatIsAlreadyTapped(bool heuristic, int seats)
    {
        using var game = Table(seats, heuristic);
        Own(game, "Dreamshackle Geist");
        ((Permanent)game.Place(game.Bob, "Craw Wurm")).Tap();
        game.SetTurn(game.Alice);
        var log = Attach(game);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.Equal([1], Mode(log));
        Assert.Equal(["Craw Wurm"], Targets(log));
    }

    private static Permanent Own(TestGame game, string name) => (Permanent)game.Place(game.Alice, name);

    private static void EmptyLibrary(TestGame game)
    {
        var library = game.Alice.Zones.Library;
        while (library.Count > 0) game.Services.Zones.MoveCard(library.CardsView[0], ZoneType.Library, ZoneType.Exile);
    }

    private static DecisionLog Attach(TestGame game)
    {
        var log = new DecisionLog();
        log.Attach(game.Game);
        return log;
    }

    private static IEnumerable<int> Mode(DecisionLog log) =>
        (IReadOnlyList<int>)Assert.Single(log.Entries, entry => entry.Decision is ChooseOption).Answer!;

    private static IEnumerable<string> Targets(DecisionLog log) =>
        ((IReadOnlyList<object>)Assert.Single(log.Entries, entry => entry.Decision is ChooseTargets).Answer!)
            .Select(target => ((Card)target).Name);

    private static TestGame Table(int seats, bool heuristic)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        var extra = seats == 4 ? seat : null;
        var game = new TestGame(seat, seat, extra, dave: extra);
        game.SetAgent(game.Alice, heuristic ? new HeuristicBotAgent()
            : new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Burn", PrioritySearchEnabled: false)));
        return game;
    }
}

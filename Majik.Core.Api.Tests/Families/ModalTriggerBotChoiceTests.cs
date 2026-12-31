using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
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

    // CR 400.7, 603.6a. Each returning Prince could in turn return any of the others.
    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    [InlineData(true, 10)]
    [InlineData(false, 10)]
    public async Task ReturningAnotherModalCreatureDoesNotRevisitTheSameEntry(bool heuristic, int count)
    {
        using var game = Table(4, heuristic);
        for (var i = 0; i < count; i++) Own(game, "Charming Prince");
        var next = game.Place(game.Alice, "Charming Prince", ZoneType.Hand);
        Assert.True(EntryReturnPolicy.WorthCasting(next, game.Alice, game.Context(game.Alice)));
        game.AddMana(game.Alice, "1W");
        var log = Attach(game);
        Assert.True(await game.CastAsync(game.Alice, next));
        await game.ResolveAsync();

        Assert.Equal([2], Mode(log));
        Assert.Equal(["Charming Prince"], Targets(log));
        Assert.Single(game.Alice.Zones.Exile.CardsView);
        Assert.True(next.IsPresentOnBattlefield);
    }

    // Require both modes so the judge must follow the return, even though a safe untargeted mode exists.
    [Fact]
    public void ARequiredReturnCanPointBackToAnEntryUnderEvaluation()
    {
        using var game = Table(4, heuristic: true);
        var prince = Own(game, "Charming Prince");
        var entry = Assert.Single(prince.Abilities.OfType<TriggeredAbility>()).Definition!;
        var printed = Assert.IsType<EffectDef.Modal>(entry.Effect);
        var both = new EffectDef.Modal(2, 2, Seq.Of(printed.Modes[1], printed.Modes[2]));
        var simple = Own(game, "Elvish Visionary");
        var repeat = ModeJudge.EntryModeWorth(game.Context(), prince, both);
        Assert.True(repeat > 0);
        game.Leave(simple, ZoneType.Graveyard);

        var definition = CardDefinition.Creature(prince.Name, "{1}{W}", 2, 2)
            .WithAbility(new TriggeredAbilityDef(entry.When, both)).Build();
        for (var i = 0; i < 3; i++)
            game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));

        Assert.Equal(repeat, ModeJudge.EntryModeWorth(game.Context(), prince, both));
    }

    // The four-seat game reduced to the position that formerly overflowed the stack.
    [Fact]
    public async Task BothBotsFinishAGameWithRepeatedModalEntries()
    {
        const int seed = 7551;
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", 8)]);
        using var game = new TestGame(seat, seat, seat, seed, dave: seat, playersGame: true);
        var refused = new List<string>();
        game.Services.Decisions.Refused += answer => refused.Add(answer.Describe());
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0 ? new HeuristicBotAgent()
                : new Majik.Bot.BotPlayerAgent(player, new Majik.Bot.BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false)));
            for (var j = 0; j < 2; j++)
            {
                game.Place(player, "Plains");
                game.Place(player, "Charming Prince");
            }
            game.Place(player, "Charming Prince", ZoneType.Hand);
        }
        var casts = game.Record<SpellCastEvent>();
        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 44).WaitAsync(HangGuard.Bound);

        Assert.NotNull(result.Winner);
        Assert.Empty(refused);
        Assert.Equal(4, casts.Count);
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

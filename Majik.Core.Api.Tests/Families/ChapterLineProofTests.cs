using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using FluentAssertions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of <see cref="ChapterLineFamily"/>, each a real game of a generated Saga. No pool Saga has every
/// chapter proved yet, so no per-card sweep has a card; each scenario plays the test card of the frame.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class ChapterLineProofTests
{
    private const string F = "line." + ChapterLineFamily.FamilyName;

    public static TheoryData<string, string?> Readings()
    {
        var data = new TheoryData<string, string?>();
        foreach (var reading in new ChapterLineProof().PoolReadings) data.Add(reading.Parameters, reading.Self);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline)]
    public Task Baseline_EveryReadingTriggersAtItsLoreCountAndDoesItsEffect(string parameters, string? self) =>
        ProofRunner.For(new ChapterLineProof()).Baseline(new LineReading(ChapterLineFamily.FamilyName, parameters, self));

    // CR 109.5, 714.3: the new controller's turn advances it, and the chapter's "you" is theirs.
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange)]
    public async Task ControlChange_TheNewControllersTurnAdvancesItAndTheTokenIsTheirs()
    {
        using var game = new TestGame();
        ChapterSagaGame.Libraries(game);
        game.SetTurn(game.Alice);
        var saga = await ChapterSagaGame.Cast(game, game.Alice, ChapterSagaGame.Chapters);
        using (game.Game.EnterScope()) saga.ChangeController(game.Bob);
        saga.Controller.Should().BeSameAs(game.Bob);

        await game.RunTurnAsync(game.Alice, turn: 2);
        ChapterSagaGame.Lore(saga).Should().Be(1, "it is not the old controller's turn that advances it");
        await game.RunTurnAsync(game.Bob, turn: 3);

        ChapterSagaGame.Army(game.Bob).Should().Be((0, 1, 0));
        ChapterSagaGame.Army(game.Alice).Should().Be((1, 0, 0));
        saga.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats)]
    public async Task ThreeSeats_TwoSagasBothAdvanceBeforeEitherChapterResolves()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        game.SetTurn(game.Alice);
        var first = await ChapterSagaGame.Cast(game, game.Alice, ChapterSagaGame.Chapters);
        var second = await ChapterSagaGame.Cast(game, game.Alice, ChapterSagaGame.Chapters);
        var chaptersAtOnce = 0;
        game.Services.EventBus.Subscribe<Majik.Core.Events.CounterAddedEvent>(e =>
        {
            if (ReferenceEquals(e.Target, second))
                ChapterSagaGame.Army(game.Alice).Wolves.Should().Be(0, "the second counter is put before the first chapter resolves");
            chaptersAtOnce++;
        });

        await game.RunTurnAsync(game.Alice, turn: 2);

        chaptersAtOnce.Should().Be(2);
        ChapterSagaGame.Lore(first).Should().Be(2);
        ChapterSagaGame.Army(game.Alice).Should().Be((2, 2, 0));
        ChapterSagaGame.Army(game.Bob).Should().Be((0, 0, 0));
        ChapterSagaGame.Army(game.Carol).Should().Be((0, 0, 0));
    }

    // CR 707.2: a copy enters with one counter of its own and starts at I; a copy of a Saga on III has none of its counters.
    [Fact]
    [ProvesFamily(F, Scenario.Copy)]
    public async Task Copy_ATokenCopyStartsAtTheFirstChapter()
    {
        using var game = new TestGame();
        ChapterSagaGame.Libraries(game);
        game.SetTurn(game.Alice);
        var original = await ChapterSagaGame.Cast(game, game.Alice, ChapterSagaGame.Chapters);
        await game.RunTurnAsync(game.Alice, turn: 2);

        Permanent copy;
        using (game.Game.EnterScope()) copy = TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        await game.ResolveAsync();

        ChapterSagaGame.Lore(copy).Should().Be(1);
        ChapterSagaGame.Lore(original).Should().Be(2);
        ChapterSagaGame.Army(game.Alice).Should().Be((2, 1, 0));
    }

    // CR 113.7a, 608.2h: the Saga leaves with a chapter on the stack, and the chapter still resolves.
    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation)]
    public async Task LastKnownInformation_AChapterOutlivesItsDestroyedSaga()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var saga = await ChapterSagaGame.Enter(game, game.Alice, ChapterSagaGame.Chapters);

        await ScenarioKit.Cast(game, game.Alice, "Disenchant", "1W", saga);
        await game.ResolveAsync();

        saga.Zone.Should().Be(ZoneType.Graveyard);
        ChapterSagaGame.Army(game.Alice).Should().Be((1, 0, 0));
    }

    // CR 614.16: an effect's counters and tokens are doubled: it enters with two, so chapter II triggers at once.
    [Fact]
    [ProvesFamily(F, Scenario.Replacement)]
    public async Task Replacement_DoublingSeasonEntersItAtTwoAndDoublesTheTokens()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");

        var saga = await ChapterSagaGame.Cast(game, game.Alice, ChapterSagaGame.Chapters);

        ChapterSagaGame.Lore(saga).Should().Be(2);
        ChapterSagaGame.Army(game.Alice).Should().Be((2, 2, 0));
    }
}

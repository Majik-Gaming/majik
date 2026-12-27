using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.ChapterSagaGame;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of <see cref="ReadAheadFamily"/>, each a real game of a generated Saga with read ahead.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ReadAheadFamily.FamilyName)]
public sealed class ReadAheadProofTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    private const string F = "line." + ReadAheadFamily.FamilyName;

    private static readonly string Text = "Read ahead\n" + Chapters;

    [Fact]
    [ProvesFamily(F, Scenario.Baseline)]
    public Task Baseline_TheSagaStartsAtTheChosenChapter() =>
        ProofRunner.For(new ReadAheadProof()).Baseline(new LineReading(ReadAheadFamily.FamilyName, ""));

    // CR 702.155, 109.5: the Saga advances from the chosen chapter on its new controller's turn.
    [Fact]
    [ProvesFamily(F, Scenario.ControlChange)]
    public async Task ControlChange_ItAdvancesFromTheChosenChapterForTheNewController()
    {
        using var game = new TestGame();
        Libraries(game);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueMode(1);
        var saga = await Cast(game, game.Alice, Text);
        using (game.Game.EnterScope()) saga.ChangeController(game.Bob);

        await game.RunTurnAsync(game.Bob, turn: 2);

        Army(game.Alice).Should().Be((0, 1, 0));
        Army(game.Bob).Should().Be((0, 0, 1));
    }

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats)]
    public async Task ThreeSeats_OnlyTheControllerChoosesAndGetsTheToken()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        game.SetTurn(game.Carol);
        game.Script(game.Carol).QueueMode(2);

        var saga = await Cast(game, game.Carol, Text);

        saga.Zone.Should().Be(ZoneType.Graveyard, "it was chosen at its final chapter");
        Army(game.Carol).Should().Be((0, 0, 1));
        Army(game.Alice).Should().Be((0, 0, 0));
        Army(game.Bob).Should().Be((0, 0, 0));
    }

    // CR 702.155, 707.2: a copy makes its own choice as it enters.
    [Fact]
    [ProvesFamily(F, Scenario.Copy)]
    public async Task Copy_ATokenCopyChoosesItsOwnChapter()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueMode(1);
        var original = await Cast(game, game.Alice, Text);
        game.Script(game.Alice).QueueMode(2);

        Permanent copy;
        using (game.Game.EnterScope())
        {
            var asked = new Majik.Core.Abilities.ResolutionContext(game.Alice, null, game.Context(game.Alice), []);
            copy = (await TokenFactory.CreateCopiesAsync(original, game.Alice, asked, 1, game.Services.Zones)).Single();
        }
        await game.ResolveAsync();

        Lore(original).Should().Be(2);
        copy.Zone.Should().NotBe(ZoneType.Battlefield, "the copy was chosen at its final chapter");
        Army(game.Alice).Should().Be((0, 1, 1));
    }

    [Fact]
    [ProvesFamily(F, Scenario.LastKnownInformation)]
    public async Task LastKnownInformation_TheChosenChapterOutlivesItsDestroyedSaga()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueMode(1);
        var saga = await Enter(game, game.Alice, Text);

        await ScenarioKit.Cast(game, game.Alice, "Disenchant", "1W", saga);
        await game.ResolveAsync();

        saga.Zone.Should().Be(ZoneType.Graveyard);
        Army(game.Alice).Should().Be((0, 1, 0));
    }

    // CR 614.16, 702.155: the chosen count is doubled, and only the chapter of the count it enters with triggers.
    [Fact]
    [ProvesFamily(F, Scenario.Replacement)]
    public async Task Replacement_DoublingSeasonDoublesTheChosenCounters()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Script(game.Alice).QueueMode(0);

        var saga = await Cast(game, game.Alice, Text);

        Lore(saga).Should().Be(2);
        Army(game.Alice).Should().Be((0, 2, 0));
    }
}

using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class MarkerCounterPartitionTests
{
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = MarkerCounterPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task ThePrintedLineAndItsHostileMutations(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        var mutations = runner.Mutations(reading).Cast<LineReading>().ToArray();
        Assert.True(mutations.Length >= 2, "the number and the counter are each changed");
        foreach (var mutation in mutations)
            Assert.True(await runner.Kills(reading, mutation), mutation.Parameters);
    }

    // No card with one of these lines has every other line built, so the seated games play each reading's ability.

    // CR 108.3, 109.5: "your upkeep" and "you control" are the controller's, not the owner's.
    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task AStolenSourceIsGivenItsCounters(LineReading reading) => Seated(reading, Variant.ControlChange);

    // CR 707.2: a token copy has no counters until its own trigger puts them.
    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task ATokenCopyIsGivenItsOwnCounters(LineReading reading) => Seated(reading, Variant.Copy);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task OnlyTheSourceChangesAtThreeSeats(LineReading reading) => Seated(reading, Variant.ThreeSeats);

    private static async Task Seated(LineReading reading, Variant variant)
    {
        using var game = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(game);
        var words = MarkerCounterGame.Words(reading);
        var definition = CardDefinition.Creature("Fixture Source", "", 3, 8);
        definition.WithAbility(TriggeredLineFamily.Frame(reading)!);
        if (words.EntersItself)
        {
            await TriggeredLineGames.Play(game, table.You, table.Foe, words,
                () => MarkerCounterGame.Arrive(game, table, definition), null);
            return;
        }
        // CR 603.2: the source was already there, so its own arrival is not the event played.
        var mark = game.Services.Triggers.PendingCount;
        var source = MarkerCounterGame.Arrive(game, table, definition);
        game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(mark));
        source.ClearSummoningSickness();
        await TriggeredLineGames.Play(game, table.You, table.Foe, words, null, source);
    }

    // CR 400.7, 113.7a: a source that left before the ability resolves is given nothing, and nothing else is.
    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ASourceThatLeftIsGivenNothing(LineReading reading)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        await TriggeredLineProof.Play(game, MarkerCounterGame.Words(reading), TriggeredLineFamily.Frame(reading),
            sourceLeaves: true);
    }

    // CR 614.1a, 122.6: an effect that doubles counters applies to the event once.
    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task DoublingSeasonDoublesTheCounters(LineReading reading)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        await TriggeredLineProof.Play(game, MarkerCounterGame.Words(reading) with { Doubler = game.Alice },
            TriggeredLineFamily.Frame(reading));
    }
}

internal sealed partial class MarkerCounterGame : TriggeredPartitionGame
{
    internal override string Id => MarkerCounterPartition.Name;

    internal static TriggeredWords Words(LineReading reading) => TriggeredWords.Of(TriggeredLineProof.Line(reading));

    // The fixture comes onto your battlefield: yours from hand, another player's taken, or a token copy of theirs.
    internal static Permanent Arrive(TestGame game, Table table, CardDefinitionBuilder definition)
    {
        var owner = table.Owner;
        var card = (Card)DefinitionBuild.Build(definition.Build(), owner);
        if (table.Variant == Variant.Copy)
        {
            var mark = game.Services.Triggers.PendingCount;
            var staged = (Permanent)game.Place(table.Foe, card);
            game.Services.Triggers.Withdraw(game.Services.Triggers.QueuedSince(mark));
            using var copying = game.Game.EnterScope();
            staged.Counters.Add(CounterType.Page, 3);
            var copy = TokenFactory.CreateCopies(staged, table.You, zones: game.Services.Zones).Single();
            copy.Counters.Count(CounterType.Page).Should().Be(0, "a copy takes no counters (CR 707.2)");
            game.Services.Zones.MoveCard(staged, ZoneType.Battlefield, ZoneType.Exile);
            return copy;
        }
        var held = (Permanent)game.Place(owner, card, ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(held, ZoneType.Hand, ZoneType.Battlefield, table.You);
        return held;
    }

    internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame) =>
        TriggeredLineProof.Play(game, Words(printed), frame);

    internal override async Task PlayCard(TestGame game, Table table, string card)
    {
        var lines = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card).ToArray();
        var line = lines.Single(found => found.Reading.Parameters.StartsWith(Id + ";", StringComparison.Ordinal));
        var words = Words(line.Reading);
        TriggeredLineProofTests.IsolatePrintedTrigger(game, line, lines);
        if (words.EntersItself)
        {
            await TriggeredLineGames.Play(game, table.You, table.Foe, words,
                () => TriggeredLineProofTests.Entry(game, table, card), null);
            return;
        }
        var source = table.Put(card);
        await TriggeredLineGames.Play(game, table.You, table.Foe, words, null, source);
    }

    [GeneratedRegex(@"put (a|an|one|two|three|four|five) (\S+) counters? on")]
    private static partial Regex Placed();

    // One more or one fewer counter, and a counter of another name.
    internal override IEnumerable<string> Mutations(string line)
    {
        var placed = Placed().Match(line);
        var (number, kind) = (placed.Groups[1].Value, placed.Groups[2].Value);
        var more = number is "a" or "an" ? "two" : "five";
        yield return line.Replace(placed.Value, $"put {more} {kind} counters on", StringComparison.Ordinal);
        yield return line.Replace($" {kind} counter", kind == "page" ? " quest counter" : " page counter",
            StringComparison.Ordinal).Replace("put an page", "put a page", StringComparison.Ordinal);
    }
}

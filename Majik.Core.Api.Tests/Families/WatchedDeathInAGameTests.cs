using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Simulation;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The proof of the watched-event partition: every reading is played against a board on which creatures of every
/// kind the words can speak of die one after another (CR 603.2, 603.10a, 700.4).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class WatchedDeathInAGameTests(ITestOutputHelper output)
{
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = WatchedEventPartition.Name;

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    /// <summary>A hand-written card with a second death trigger cannot have one of them played alone: nothing tells the two
    /// abilities apart, so its line is not proved here.</summary>
    internal static bool PlaysLine(CardEntity card, PrintedLine line) =>
        !IsDeathLine(line.Text) || NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        || !EmbeddedCardRepository.HasFactory(card.Name)
        || PrintedLines.Of(card).Count(other => IsDeathLine(other.Text)) < 2;

    private static bool IsDeathLine(string text) => text.Contains(" dies, ", StringComparison.Ordinal)
        || text.Contains(" die, ", StringComparison.Ordinal) || text.Contains(" the battlefield, ", StringComparison.Ordinal);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task EveryReadingTriggersOnTheDeathsItsWordsName(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutation in runner.Mutations(reading).Cast<LineReading>())
            Assert.True(await runner.Kills(reading, mutation), mutation.Parameters);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task EveryCardsCopyWatchesItsOwnDeaths() =>
        new TriggeredLineProof().Sweep(Partition, Variant.Copy, TriggeredLineProofTests.Plays, output);

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task AStolenSourceWatchesForItsController() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ControlChange, TriggeredLineProofTests.Plays, output);

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task AThirdSeatsDeathsAreAskedTheSameWords() =>
        new TriggeredLineProof().Sweep(Partition, Variant.ThreeSeats, TriggeredLineProofTests.Plays, output);

    // CR 113.7a, 603.10a: the ability is on the stack without its source; what it does to a player still happens.
    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheSourceLeavesWithTheFiringWaiting()
    {
        foreach (var reading in PoolReadings())
        {
            using var game = Table.New(deck: ScenarioKit.Library);
            var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
            var you = Table.Of(game).You;
            var source = Source(game, you, words, TriggeredLineFamily.Frame(reading));
            var victim = TriggeredLineGames.ANamedVictim(game, words, you, source);
            if (words.Optional) game.Script(you).QueueYesNo(true);
            DiesDrawProof.Kill(game, victim);
            game.Services.Triggers.PendingCount.Should().Be(1, reading.Parameters);
            game.Leave(source, ZoneType.Exile);
            // Words about leaving the battlefield can name the source's own leaving, a second firing.
            var firings = game.Services.Triggers.PendingCount;
            if (words.Optional && firings > 1) game.Script(you).QueueYesNo(true);
            var (hand, life) = (you.Zones.Hand.GetCards().Count(), you.LifeTotal);

            await game.ResolveAsync();

            you.Zones.Hand.GetCards().Count().Should().Be(hand + words.Draws * firings, reading.Parameters);
            you.LifeTotal.Should().Be(life + words.Gains * firings, reading.Parameters);
            source.Zone.Should().Be(ZoneType.Exile, reading.Parameters);
        }
    }

    // CR 614.6, 700.4: exiled instead, it never dies.
    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task AGraveyardReplacedByExileTriggersNothing()
    {
        foreach (var reading in PoolReadings())
        {
            using var game = Table.New(deck: ScenarioKit.Library);
            var words = TriggeredWords.Of(TriggeredLineProof.Line(reading));
            var you = Table.Of(game).You;
            var source = Source(game, you, words, TriggeredLineFamily.Frame(reading));
            var victim = TriggeredLineGames.ANamedVictim(game, words, you, source);
            await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);

            DiesDrawProof.Kill(game, victim);

            victim.Zone.Should().Be(ZoneType.Exile, reading.Parameters);
            // CR 614.6: it still left the battlefield.
            game.Services.Triggers.PendingCount.Should().Be(
                words.Trigger.Contains("the battlefield", StringComparison.Ordinal)
                    && words.Trigger.Contains("leave", StringComparison.Ordinal) ? 1 : 0, reading.Parameters);
        }
    }

    private static LineReading[] PoolReadings()
    {
        var proof = new TriggeredLineProof();
        var readings = proof.PoolReadings.Where(reading => proof.PartitionOf(reading) == Partition).ToArray();
        readings.Should().NotBeEmpty();
        return readings;
    }

    /// <summary>A card of the test's own carrying the reading: it has the types the words name, so that "a" would catch it.</summary>
    private static Permanent Source(TestGame game, Player owner, TriggeredWords words, TriggeredAbilityDef? frame)
    {
        // CR 301.5, 303.4m: an attachment names its host by either word.
        var definition = TriggeredLineGames.NamesAHost(words.Trigger)
            ? CardDefinition.Artifact("Fixture Source", "").WithSubtypes(CardSubtype.Equipment)
            : CardDefinition.Creature("Fixture Source", "", 3, 8);
        var subtypes = Regex.Matches(words.Trigger, @"\b[A-Z]\w+\b")
            .Select(match => Enum.TryParse<CardSubtype>(match.Value, out var type) ? type : (CardSubtype?)null)
            .OfType<CardSubtype>().ToArray();
        if (subtypes.Length > 0) definition.WithSubtypes(subtypes);
        if (frame is not null) definition.WithAbility(frame);
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner));
    }

    private sealed class WatchedEventGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame)
        {
            var words = TriggeredWords.Of(TriggeredLineProof.Line(printed));
            var source = Source(game, game.Alice, words, frame);
            return TriggeredLineGames.PlayDeaths(game, game.Alice, words, source);
        }

        internal override Task PlayCard(TestGame game, Table table, string card)
        {
            var proof = new TriggeredLineProof();
            var lines = FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card)
                .Where(found => proof.PartitionOf(found.Reading) == Partition).ToArray();
            // Each death line of the card is played on a game of its own, with every other triggered ability silenced.
            return PlayLines(game, table, card, lines);
        }

        private static async Task PlayLines(TestGame first, Table table, string card, IReadOnlyList<FoundLine> lines)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                using var next = i == 0 ? null : Table.New(table.Variant, ScenarioKit.Library);
                var game = next ?? first;
                var at = next is null ? table : Table.Of(next);
                // CR 303.4f: a token copy of an Aura is made only where it can be attached.
                if (TriggeredLineGames.NamesAHost(TriggeredWords.Of(TriggeredLineProof.Line(lines[i].Reading)).Trigger))
                    game.Place(at.You, "Grizzly Bears");
                var source = at.Put(card);
                var frame = TriggeredLineFamily.Frame(lines[i].Reading)!;
                // A card written by hand has no frame to tell its abilities by; its one departure is the one that watches a move.
                var byHand = NamedCardFactory.DeclaredDefinitionOf(card) is null && EmbeddedCardRepository.HasFactory(card);
                game.Services.Triggers.AddAbilitySuppression(lines[i], ability => ability is TriggeredAbility { Source: var by }
                    && ReferenceEquals(by, source) && (byHand
                        ? ability.Condition.EventType != typeof(Majik.Core.Events.CardMovedEvent)
                        : !(ability is TriggeredAbility { Program: TriggerProgram.FrameProgram program } && program.Frame == frame)));
                await TriggeredLineGames.PlayDeaths(game, at.You, TriggeredWords.Of(TriggeredLineProof.Line(lines[i].Reading)), source);
            }
        }

        internal override IEnumerable<string> Mutations(string line)
        {
            string[] changed =
            [
                Regex.Replace(line, "you control", "an opponent controls"),
                Regex.Replace(line, "an opponent controls", "you control"),
                line.Replace("another ", "a ", StringComparison.Ordinal),
                line.Replace("other ", "", StringComparison.Ordinal),
                line.Replace(" dies,", " leaves the battlefield,", StringComparison.Ordinal),
                line.Replace(" leaves the battlefield,", " dies,", StringComparison.Ordinal),
                line.Replace(" is put into a graveyard from the battlefield,", " leaves the battlefield,", StringComparison.Ordinal),
                line.Replace("nontoken ", "", StringComparison.Ordinal),
                line.Replace("creature token", "nontoken creature", StringComparison.Ordinal),
                Regex.Replace(line, @"(power|toughness) (\d+)", m => $"{m.Groups[1].Value} {int.Parse(m.Groups[2].Value) + 2}"),
            ];
            return changed.Where(mutant => mutant != line).Distinct(StringComparer.Ordinal);
        }
    }
}

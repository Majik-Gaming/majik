using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Majik.Bot.Decks.Commander;
using Majik.Bot.Probes;
using Majik.Core.CardData;
using Majik.Core.Rules;
using Xunit;

namespace Majik.Bot.Tests.Probes;

public sealed class CommanderAdmissionTests
{
    private const string Revision = "0123456789abcdef0123456789abcdef01234567";
    private static readonly ICardRepository Cards = EmbeddedCardRepository.Shared;

    private static CommanderGateDeck[] TestDecks() =>
        new[] { "Audit A", "Audit B", "Audit C", "Audit D" }
            .Select(name => new CommanderGateDeck(name, [new($"{name} leader", 1, true), new("Plains", 99)]))
            .ToArray();

    private static IReadOnlyDictionary<string, string> TestManifests() =>
        TestDecks().ToDictionary(deck => deck.Name, deck => Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes($"{deck.Name} leader\t1\t1\nPlains\t99\t0\n"))), StringComparer.Ordinal);

    [Fact]
    public async Task ShuffledDecksAndSplitQuantitiesRetainOneManifestAndReport()
    {
        var decks = TestDecks();
        var shuffled = decks.Reverse().Select(deck => deck with
        {
            List = [new("Plains", 64), deck.List[0], new("Plains", 35)],
        }).ToArray();
        var manifests = TestManifests();
        await using var stream = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(shuffled));
        var original = StockCommanderLists.Verify(decks, manifests);
        var reordered = await StockCommanderLists.ReadAsync(stream, manifests);
        Assert.Equal(original.ManifestSetId, reordered.ManifestSetId);
        Assert.Equal(64, original.ManifestSetId.Length);
        Assert.Equal(decks.Select(deck => deck.Name), reordered.Decks.Select(deck => deck.Name));
        Assert.All(reordered.Decks, deck => Assert.Equal(99, deck.List.Single(row => row.Name == "Plains").Count));

        var expected = JsonSerializer.SerializeToUtf8Bytes(Ready(original));
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Equal(expected, JsonSerializer.SerializeToUtf8Bytes(Ready(reordered)));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData("\"Name\":\"Audit A\"", "\"Name\":\"Unknown deck\"")]
    [InlineData("\"List\":[", "\"List\":[]")]
    [InlineData("\"Name\":\"Audit A leader\"", "\"Name\":\"Other leader\"")]
    [InlineData("\"Count\":1", "\"Count\":0")]
    [InlineData("\"Count\":1", "\"Count\":1")]
    [InlineData("\"IsCommander\":true", "\"IsCommander\":false")]
    public async Task DuplicatePropertiesAreRejectedEvenWhenTheLastValueMatches(string last, string first)
    {
        var json = JsonSerializer.Serialize(TestDecks());
        var position = json.IndexOf(last, StringComparison.Ordinal);
        Assert.True(position >= 0);
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json.Insert(position, first + ",")));
        await Assert.ThrowsAsync<JsonException>(() => StockCommanderLists.ReadAsync(stream, TestManifests()));
    }

    [Theory]
    [InlineData("substitution")]
    [InlineData("count")]
    [InlineData("commander")]
    [InlineData("invalid count")]
    [InlineData("delimiter")]
    [InlineData("null entry")]
    public void AnIncorrectListCannotMatchTheManifest(string change)
    {
        var decks = TestDecks();
        var leader = decks[0].List[0];
        var basic = decks[0].List[1];
        decks[0] = decks[0] with
        {
            List = change switch
            {
                "substitution" => [leader, basic with { Name = "Island" }],
                "count" => [leader with { Count = 2 }, basic with { Count = 98 }],
                "commander" => [leader with { IsCommander = false }, basic],
                "invalid count" => [leader, basic, basic with { Count = 0 }],
                "delimiter" => [leader with { Name = "Audit A leader\t" }, basic],
                _ => [leader, null!, basic],
            },
        };

        Assert.Throws<InvalidDataException>(() => StockCommanderLists.Verify(decks, TestManifests()));
    }

    [Fact]
    public void MissingAndDuplicateDeckNamesAreRejected()
    {
        var decks = TestDecks();
        Assert.Throws<InvalidDataException>(() => StockCommanderLists.Verify(decks[..3], TestManifests()));
        decks[3] = decks[0];
        Assert.Throws<InvalidDataException>(() => StockCommanderLists.Verify(decks, TestManifests()));
    }

    [Fact]
    public async Task APlayableControlCannotStandInForTheStockDecks()
    {
        var mislabeled = new[] { "Animated Army", "Reign of Dragons", "Temur Roar", "Tramplesaurus Rex" }
            .Select(name => new CommanderGateDeck(name, BotCommanderDeckCatalog.Get("AureliaAggro").List));
        await using var stream = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(mislabeled));
        await Assert.ThrowsAsync<InvalidDataException>(() => StockCommanderLists.ReadAsync(stream));
    }

    [Fact]
    public void MergedRowsAddUpABasicLandAndStillRefuseASecondCopyOfAnyOtherCard()
    {
        var deck = new CommanderGateDeck("Invented", [
            new("Plains", 40), new("Craw Wurm", 1), new("plains", 30), new("Craw Wurm", 1), new("Plains", 28)]);
        Assert.Contains(CommanderAdmission.Problems(deck, Cards, 2), p => p.Kind == DeckProblemKind.InvalidEntry);

        var merged = CommanderAdmission.MergeRows(deck, Cards);

        Assert.Equal([new("Plains", 98), new("Craw Wurm", 2)], merged.List);
        var problems = CommanderAdmission.Problems(merged, Cards, 2);
        Assert.DoesNotContain(problems, p => p.Kind == DeckProblemKind.InvalidEntry);
        Assert.Equal("Craw Wurm", Assert.Single(problems, p => p.Kind == DeckProblemKind.TooManyCopies).CardName);
    }

    [Fact]
    public void MergedRowsKeepTheCommanderAndAnEmptyRowApart()
    {
        DeckListEntry[] rows = [new("Plains", 1, true), new("Plains", 98), new("Plains", 0)];
        Assert.Equal(rows, CommanderAdmission.MergeRows(new CommanderGateDeck("Invented", rows), Cards).List);
    }

    [Fact]
    public void AFormatProblemBlocksOtherwisePlayableCards()
    {
        var problems = CommanderAdmission.Problems(new CommanderGateDeck("No commander", [new("Plains", 100)]), Cards, 2);
        Assert.Contains(problems, problem => problem.Kind == DeckProblemKind.Commander && problem.CardName is null);
        Assert.DoesNotContain(problems, problem => problem.Kind is DeckProblemKind.NotImplemented or DeckProblemKind.NotPlayable);
    }

    [Fact]
    public void SeatRefusalsAndFormatProblemsStayDistinctAndPublicOutputOmitsDetails()
    {
        var stock = StockCommanderLists.Verify(TestDecks(), TestManifests());
        var result = CommanderAdmission.Audit(stock, Revision, Cards, (deck, _, seats) => (deck.Name, seats) switch
        {
            ("Audit A", 4) => [
                new(DeckProblemKind.NotPlayable, "Craw Wurm", "private text"),
                new(DeckProblemKind.NotPlayable, "craw wurm", "private text"),
                new(DeckProblemKind.DeckSize, null, "private text"),
            ],
            ("Audit B", 4) => [new(DeckProblemKind.NotImplemented, "Craw Wurm", "private text")],
            _ => [],
        });

        var summary = result.Summary;
        Assert.Equal(8, summary.Decks.Count);
        Assert.True(summary.Decks.Single(deck => deck.Deck == "Audit A" && deck.Seats == 2).Admitted);
        var blocked = summary.Decks.Single(deck => deck.Deck == "Audit A" && deck.Seats == 4);
        Assert.False(blocked.Admitted);
        Assert.Equal((3, 1, 1), (blocked.ProblemCount, blocked.FormatProblemCount, blocked.DistinctRefusedCards));
        Assert.Equal(new CommanderAuditTable(2, 4, 0), summary.Tables[0]);
        Assert.Equal(new CommanderAuditTable(4, 2, 1), summary.Tables[1]);
        Assert.False(summary.AllReady);
        Assert.False(summary.GamesVerified);
        Assert.DoesNotContain("Craw Wurm", JsonSerializer.Serialize(summary));
        Assert.DoesNotContain("private text", JsonSerializer.Serialize(result));
        Assert.Contains(result.Details.SelectMany(detail => detail.Problems),
            problem => problem.Kind == DeckProblemKind.DeckSize && problem.CardName is null);
    }

    [Fact]
    public void OnlyACompleteMatrixCanBeReadyAndItDoesNotVerifyGames()
    {
        var report = Ready(StockCommanderLists.Verify(TestDecks(), TestManifests()));
        Assert.True(report.AllReady);
        Assert.False(report.GamesVerified);
        Assert.False((report with { Decks = report.Decks.Take(7).ToArray() }).AllReady);
        Assert.False((report with { Decks = [.. report.Decks.Skip(1), report.Decks[1]] }).AllReady);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1.0.0")]
    [InlineData("1.0.0+0123456789abcdef0123456789abcdef01234568")]
    public void AMissingOrMismatchedAssemblyRevisionCannotBeAudited(string? stale)
    {
        Assert.Throws<InvalidDataException>(() =>
            CommanderAuditRevision.Require(Revision, [("Majik.Console", $"1.0.0+{Revision}"), ("Majik.Core", stale)]));
        Assert.Throws<InvalidDataException>(() =>
            CommanderAuditRevision.Require(Revision[..8], [("Majik.Console", $"1.0.0+{Revision}")]));
        Assert.Equal(Revision, CommanderAuditRevision.Require(Revision.ToUpperInvariant(), [("Majik.Console", $"1.0.0+{Revision}")]));
    }

    private static CommanderAuditReport Ready(StockCommanderLists stock) =>
        CommanderAdmission.Audit(stock, Revision, Cards, (_, _, _) => []).Summary;
}

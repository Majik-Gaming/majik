using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Majik.Bot.Probes;
using Majik.Core.Rules;
using Xunit;

namespace Majik.Bot.Tests.Probes;

public sealed class CommanderAdmissionComparisonTests
{
    private const string Baseline = "0123456789012345678901234567890123456789";
    private const string Candidate = "abcdef0123abcdef0123abcdef0123abcdef0123";
    private const string FirstDeck = "Animated Army";
    private const string SecondDeck = "Reign of Dragons";
    private const string FirstCard = "Private Fixture Alpha";
    private const string SecondCard = "Private Fixture Beta";
    private const string OtherCard = "Private Fixture Gamma";
    private static readonly CommanderAuditProblem FormatProblem = new(DeckProblemKind.DeckSize, null);
    private static readonly JsonSerializerOptions Json = CommanderAuditJson.Reports;

    [Fact]
    public async Task MultipleArmsMatchExactlyAtBothSeatsAndOnlyPrivateOutputNamesCards()
    {
        var result = await CompareAsync(
            Make(Baseline, (deck, _) => deck switch
            {
                FirstDeck => [Refusal(FirstCard), Refusal(OtherCard)],
                SecondDeck => [Refusal(SecondCard), Refusal(FirstCard)],
                _ => [],
            }),
            Make(Candidate, (deck, _) => deck switch
            {
                FirstDeck => [Refusal(OtherCard, DeckProblemKind.NotPlayable)],
                SecondDeck => [],
                _ => [],
            }),
            Arms((SecondDeck, [SecondCard, FirstCard]), (FirstDeck, [FirstCard])));

        Assert.True(result.Summary.MatchesExpectedRemovals);
        Assert.False(result.Summary.GamesVerified);
        Assert.Collection(result.Summary.Decks.Where(row => row.Deck == FirstDeck),
            row => AssertRemoval(row, 2, 1), row => AssertRemoval(row, 4, 1));
        Assert.Collection(result.Summary.Decks.Where(row => row.Deck == SecondDeck),
            row => AssertRemoval(row, 2, 2), row => AssertRemoval(row, 4, 2));
        Assert.All(result.Summary.Decks, row => Assert.True(row.MatchesExpectedRemovals));
        Assert.All(result.Details.Decks.Where(row => row.Deck == SecondDeck),
            row => Assert.Equal([FirstCard, SecondCard], row.Removed));
        var aggregate = JsonSerializer.Serialize(result.Summary, Json);
        Assert.DoesNotContain("Private Fixture", aggregate, StringComparison.Ordinal);
        Assert.Contains(FirstCard, JsonSerializer.Serialize(result.Details, Json), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("wrong removal")]
    [InlineData("one seat")]
    [InlineData("another deck")]
    [InlineData("new refusal")]
    [InlineData("different format kind")]
    [InlineData("different format card")]
    [InlineData("different format count")]
    public async Task ExactModeDetectsUnexpectedChangesEvenWhenCountsAgree(string change)
    {
        var changesFormat = change.StartsWith("different format", StringComparison.Ordinal);
        var result = await CompareAsync(
            Make(Baseline, (deck, _) => deck == FirstDeck
                ? changesFormat ? [Refusal(FirstCard), Refusal(SecondCard), FormatProblem, FormatProblem]
                    : [Refusal(FirstCard), Refusal(SecondCard)]
                : [Refusal(OtherCard)]),
            Make(Candidate, (deck, seats) => deck != FirstDeck
                ? change == "another deck" ? [] : [Refusal(OtherCard)]
                : change switch
                {
                    "wrong removal" => [Refusal(FirstCard)],
                    "one seat" when seats == 4 => [Refusal(FirstCard), Refusal(SecondCard)],
                    "new refusal" => [Refusal(OtherCard)],
                    "different format kind" => [Refusal(SecondCard), new(DeckProblemKind.Sideboard, null), FormatProblem],
                    "different format card" => [Refusal(SecondCard), new(DeckProblemKind.DeckSize, OtherCard), FormatProblem],
                    "different format count" => [Refusal(SecondCard), FormatProblem],
                    _ => [Refusal(SecondCard)],
                }),
            Arms((FirstDeck, [FirstCard])));
        Assert.False(result.Summary.MatchesExpectedRemovals);
        Assert.Contains(result.Summary.Decks, row => row.MatchesExpectedRemovals == false);
        if (changesFormat)
            Assert.All(result.Summary.Decks.Where(row => row.Deck == FirstDeck), row => Assert.True(row.FormatChanged));
    }

    [Fact]
    public async Task ReportsAreDeterministicAcrossRowTableProblemAndExpectationOrder()
    {
        var before = Make(Baseline, (_, _) =>
            [Refusal(FirstCard), new(DeckProblemKind.DeckSize, OtherCard), FormatProblem,
                Refusal(SecondCard, DeckProblemKind.NotPlayable)]);
        var after = Make(Candidate, (deck, _) => deck is FirstDeck or SecondDeck
            ? [FormatProblem, new(DeckProblemKind.DeckSize, OtherCard)]
            : [Refusal(FirstCard), FormatProblem, Refusal(SecondCard), new(DeckProblemKind.DeckSize, OtherCard)]);
        var first = await CompareAsync(before, after, Arms((FirstDeck, [FirstCard, SecondCard]), (SecondDeck, [SecondCard, FirstCard])));
        var reordered = await CompareAsync(Reverse(before), Reverse(after),
            Arms((SecondDeck, [FirstCard, SecondCard]), (FirstDeck, [SecondCard, FirstCard])));

        Assert.False(first.Summary.MatchesExpectedRemovals);
        Assert.All(first.Summary.Decks, row => Assert.False(row.FormatChanged));
        Assert.Equal(JsonSerializer.Serialize(first, Json), JsonSerializer.Serialize(reordered, Json));
        var plain = await CompareAsync(before, after);
        Assert.Null(plain.Summary.MatchesExpectedRemovals);
        Assert.All(plain.Summary.Decks, row => Assert.Null(row.MatchesExpectedRemovals));
        var clean = Make(Baseline, (_, _) => [Refusal(FirstCard), Refusal(SecondCard, DeckProblemKind.NotPlayable)]);
        Assert.True((await CompareAsync(clean, Reverse(clean), "[]", expectedCandidate: Baseline)).Summary.MatchesExpectedRemovals);
    }

    [Theory]
    [InlineData("short SHA")]
    [InlineData("stale aggregate")]
    [InlineData("stale details")]
    [InlineData("wrong manifest")]
    [InlineData("mismatched manifest")]
    [InlineData("missing aggregate row")]
    [InlineData("missing private row")]
    [InlineData("wrong seat")]
    [InlineData("unknown deck")]
    [InlineData("duplicate row")]
    [InlineData("missing table")]
    [InlineData("duplicate table")]
    [InlineData("wrong total")]
    [InlineData("wrong histogram")]
    [InlineData("wrong format count")]
    [InlineData("wrong deck size")]
    [InlineData("wrong distinct cards")]
    [InlineData("missing card name")]
    [InlineData("invalid card name")]
    [InlineData("wrong admitted flag")]
    [InlineData("missing admitted flag")]
    [InlineData("wrong ready flag")]
    [InlineData("wrong game flag")]
    [InlineData("unsupported schema")]
    public async Task InconsistentAuditEvidenceIsRejected(string defect)
    {
        var before = Make(Baseline, (_, _) => [Refusal(FirstCard), FormatProblem]);
        var after = Make(Candidate, (_, _) => [Refusal(FirstCard), FormatProblem]);
        var aggregate = JsonSerializer.SerializeToNode(after.Aggregate, Json)!.AsObject();
        var details = JsonSerializer.SerializeToNode(after.Details, Json)!.AsObject();
        ChangeEvidence(aggregate, details, defect);
        await Assert.ThrowsAsync<InvalidDataException>(() => CompareJsonAsync(before, aggregate.ToJsonString(), details.ToJsonString(),
            expectedCandidate: defect == "short SHA" ? Candidate[..8] : Candidate));
    }

    [Theory]
    [InlineData("aggregate", "{")]
    [InlineData("aggregate", "{\"sourceRevision\":\"x\",\"sourceRevision\":\"y\"}")]
    [InlineData("aggregate", "{\"unexpected\":17}")]
    [InlineData("details", "{\"decks\":[{\"deck\":\"x\",\"deck\":\"y\"}]}")]
    [InlineData("details", "{\"decks\":[{\"problems\":[{\"kind\":1,\"kind\":2}]}]}")]
    [InlineData("details", "{\"sourceRevision\":\"x\"}")]
    [InlineData("expectation", "[{\"deck\":\"Animated Army\",\"cards\":[\"A\"],\"cards\":[\"B\"]}]")]
    [InlineData("expectation", "[{\"deck\":\"Animated Army\"}]")]
    public async Task MalformedDuplicateAndUnknownJsonIsRejected(string input, string malformed)
    {
        var before = Make(Baseline, (_, _) => []);
        var after = Make(Candidate, (_, _) => []);
        await Assert.ThrowsAnyAsync<JsonException>(() => CompareJsonAsync(before,
            input == "aggregate" ? malformed : JsonSerializer.Serialize(after.Aggregate, Json),
            input == "details" ? malformed : JsonSerializer.Serialize(after.Details, Json),
            input == "expectation" ? malformed : null));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{\"deck\":\"Unknown\",\"cards\":[\"A\"]}]")]
    [InlineData("[{\"deck\":\"Animated Army\",\"cards\":[]}]")]
    [InlineData("[{\"deck\":\"Animated Army\",\"cards\":[\"A\",\"A\"]}]")]
    [InlineData("[{\"deck\":\"Animated Army\",\"cards\":[\" A\"]}]")]
    [InlineData("[{\"deck\":\"Animated Army\",\"cards\":[null]}]")]
    [InlineData("[{\"deck\":\"Animated Army\",\"cards\":[\"A\"]},{\"deck\":\"Animated Army\",\"cards\":[\"B\"]}]")]
    public async Task ExpectedRemovalsRequireUniqueNonemptyDeckArmsAndExactNames(string expectation)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            CompareAsync(Make(Baseline, (_, _) => []), Make(Candidate, (_, _) => []), expectation));
    }

    private static void ChangeEvidence(JsonObject aggregate, JsonObject details, string defect)
    {
        var rows = aggregate["decks"]!.AsArray();
        var diagnostics = details["decks"]!.AsArray();
        var totals = aggregate["tables"]!.AsArray();
        switch (defect)
        {
            case "stale aggregate": aggregate["sourceRevision"] = Baseline; break;
            case "stale details": details["sourceRevision"] = Baseline; break;
            case "wrong manifest":
                aggregate["manifestSetId"] = new string('a', 64);
                details["manifestSetId"] = new string('a', 64);
                break;
            case "mismatched manifest": details["manifestSetId"] = new string('a', 64); break;
            case "missing aggregate row": rows.RemoveAt(0); break;
            case "missing private row": diagnostics.RemoveAt(0); break;
            case "wrong seat": rows[0]!["seats"] = 3; break;
            case "unknown deck": diagnostics[0]!["deck"] = "Unknown"; break;
            case "duplicate row": diagnostics[1] = diagnostics[0]!.DeepClone(); break;
            case "missing table": totals.RemoveAt(0); break;
            case "duplicate table": totals[1] = totals[0]!.DeepClone(); break;
            case "wrong total": totals[0]!["distinctRefusedCards"] = 7; break;
            case "wrong histogram": rows[0]!["problemCounts"]![0]!["count"] = 5; break;
            case "wrong format count": rows[0]!["formatProblemCount"] = 0; break;
            case "wrong deck size": rows[0]!["cards"] = 99; break;
            case "wrong distinct cards": rows[0]!["distinctCards"] = 77; break;
            case "missing card name": diagnostics[0]!["problems"]![0]!["cardName"] = null; break;
            case "invalid card name": diagnostics[0]!["problems"]![0]!["cardName"] = FirstCard + " "; break;
            case "wrong admitted flag": rows[0]!["admitted"] = true; break;
            case "missing admitted flag": rows[0]!.AsObject().Remove("admitted"); break;
            case "wrong ready flag": aggregate["allReady"] = true; break;
            case "wrong game flag": aggregate["gamesVerified"] = true; break;
            case "unsupported schema": aggregate["schemaVersion"] = 2; break;
        }
    }

    private static void AssertRemoval(CommanderComparisonRow row, int seats, int removed)
    {
        Assert.Equal(seats, row.Seats);
        Assert.Equal(removed, row.RemovedCards);
        Assert.Equal(0, row.AddedCards);
    }

    private static CommanderAuditProblem Refusal(string card, DeckProblemKind kind = DeckProblemKind.NotImplemented) => new(kind, card);

    private static string Arms(params (string Deck, string[] Cards)[] arms) =>
        JsonSerializer.Serialize(arms.Select(arm => new { arm.Deck, arm.Cards }), Json);

    private static Snapshot Make(string revision, Func<string, int, CommanderAuditProblem[]> problems)
    {
        int[] seats = [2, 4];
        var diagnostics = (from deck in StockCommanderLists.Names
                           from count in seats
                           select new CommanderAuditDetail(deck, count, problems(deck, count))).ToArray();
        var rows = diagnostics.Select(row => new CommanderAuditRow(row.Deck, row.Seats, 100, 80, row.Problems.Count,
            row.Problems.Count(problem => !CommanderAdmission.IsCardRefusal(problem.Kind)),
            CommanderAdmission.RefusedCards(row.Problems).Distinct(StringComparer.Ordinal).Count(),
            row.Problems.GroupBy(problem => problem.Kind).Select(group => new CommanderProblemCount(group.Key, group.Count())).ToArray()))
            .ToArray();
        var totals = seats.Select(count => new CommanderAuditTable(count,
            rows.Count(row => row.Seats == count && row.Admitted), diagnostics.Where(row => row.Seats == count)
                .SelectMany(row => CommanderAdmission.RefusedCards(row.Problems)).Distinct(StringComparer.Ordinal).Count()))
            .ToArray();
        return new Snapshot(new(revision, StockCommanderLists.ExpectedManifestSetId, rows, totals),
            new(revision, StockCommanderLists.ExpectedManifestSetId, diagnostics));
    }

    private static Snapshot Reverse(Snapshot input) => new(
        input.Aggregate with
        {
            Decks = input.Aggregate.Decks.Reverse().Select(row => row with { ProblemCounts = row.ProblemCounts.Reverse().ToArray() }).ToArray(),
            Tables = input.Aggregate.Tables.Reverse().ToArray(),
        },
        input.Details with
        {
            Decks = input.Details.Decks.Reverse().Select(row => row with { Problems = row.Problems.Reverse().ToArray() }).ToArray(),
        });

    private static Task<CommanderComparisonResult> CompareAsync(Snapshot baseline, Snapshot candidate, string? expected = null,
        string expectedCandidate = Candidate) =>
        CompareJsonAsync(baseline, JsonSerializer.Serialize(candidate.Aggregate, Json),
            JsonSerializer.Serialize(candidate.Details, Json), expected, expectedCandidate);

    private static async Task<CommanderComparisonResult> CompareJsonAsync(Snapshot baseline, string candidateAggregate,
        string candidateDetails, string? expected = null, string expectedCandidate = Candidate)
    {
        using var baseAggregate = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(baseline.Aggregate, Json));
        using var baseDetails = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(baseline.Details, Json));
        using var nextAggregate = new MemoryStream(Encoding.UTF8.GetBytes(candidateAggregate));
        using var nextDetails = new MemoryStream(Encoding.UTF8.GetBytes(candidateDetails));
        using var expectation = expected is null ? null : new MemoryStream(Encoding.UTF8.GetBytes(expected));
        return await CommanderAdmissionComparison.CompareAsync(new(Baseline, baseAggregate, baseDetails),
            new(expectedCandidate, nextAggregate, nextDetails), expectation);
    }

    private sealed record Snapshot(CommanderAuditReport Aggregate, CommanderAuditPrivateReport Details);
}

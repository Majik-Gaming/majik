using System.Text.Json;
using Majik.Core.Rules;

namespace Majik.Bot.Probes;

public static class CommanderAdmissionComparison
{
    public static async Task<CommanderComparisonResult> CompareAsync(CommanderAuditInput baseline,
        CommanderAuditInput candidate, Stream? expectedRemovals = null)
    {
        var before = await ReadAuditAsync(baseline);
        var after = await ReadAuditAsync(candidate);
        var expected = expectedRemovals is null ? null : await ReadExpectedRemovalsAsync(expectedRemovals);
        var sameRevision = before.Revision == after.Revision;
        var rows = new List<CommanderComparisonRow>(before.Decks.Count);
        var details = new List<CommanderComparisonDetail>(before.Decks.Count);
        foreach (var (key, old) in before.Decks.OrderBy(pair => pair.Key.Deck, StringComparer.Ordinal)
                     .ThenBy(pair => pair.Key.Seats))
        {
            var current = after.Decks[key];
            if (old.DistinctCards != current.DistinctCards)
                throw new InvalidDataException("The reports disagree on the stock deck card counts.");

            var removed = old.Refused.Keys.Except(current.Refused.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            var added = current.Refused.Keys.Except(old.Refused.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            var formatChanged = !old.Format.SequenceEqual(current.Format);
            if (sameRevision && (added.Length != 0 || removed.Length != 0 || formatChanged ||
                old.Refused.Any(problem => current.Refused[problem.Key] != problem.Value)))
                throw new InvalidDataException("The audit reports give contradictory results for the same revision.");

            bool? matches = expected is null ? null : added.Length == 0 && old.Format.Length == 0 && current.Format.Length == 0 &&
                removed.SequenceEqual(expected.GetValueOrDefault(key.Deck) ?? [], StringComparer.Ordinal);
            rows.Add(new CommanderComparisonRow(key.Deck, key.Seats, old.Refused.Count, current.Refused.Count,
                removed.Length, added.Length, old.Format.Length, current.Format.Length, formatChanged, matches));
            details.Add(new CommanderComparisonDetail(key.Deck, key.Seats, removed, added, old.Format, current.Format));
        }

        var result = new CommanderComparisonReport(before.Revision, after.Revision, StockCommanderLists.ExpectedManifestSetId,
            rows, expected is null ? null : rows.All(row => row.MatchesExpectedRemovals == true));
        return new CommanderComparisonResult(result,
            new CommanderComparisonPrivateReport(result.BaseRevision, result.CandidateRevision, result.ManifestSetId, details));
    }

    private static async Task<Audit> ReadAuditAsync(CommanderAuditInput input)
    {
        var revision = CommanderAuditRevision.Normalize(input.ExpectedRevision);
        var aggregate = await CommanderAuditJson.ReadReportAsync<CommanderAuditReport>(input.Aggregate, CheckMetadata);
        var details = await CommanderAuditJson.ReadReportAsync<CommanderAuditPrivateReport>(input.Details);
        if (aggregate is null || details is null)
            throw new InvalidDataException("Each revision requires an aggregate and a private audit report.");
        if (!string.Equals(revision, aggregate.SourceRevision, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(revision, details.SourceRevision, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The audit reports do not match their expected revision.");
        if (!IsStockManifest(aggregate.ManifestSetId) || !IsStockManifest(details.ManifestSetId))
            throw new InvalidDataException("The audit reports do not identify the verified stock manifest set.");

        var rows = Matrix(aggregate.Decks, row => (row.Deck, row.Seats));
        var diagnostics = Matrix(details.Decks, row => (row.Deck, row.Seats));
        var decks = rows.ToDictionary(pair => pair.Key, pair => Reconcile(pair.Value, diagnostics[pair.Key]));
        if (decks.GroupBy(pair => pair.Key.Deck, StringComparer.Ordinal)
            .Any(group => group.Select(pair => pair.Value.DistinctCards).Distinct().Count() != 1))
            throw new InvalidDataException("The tables disagree on the stock deck card counts.");

        CheckTables(aggregate, decks);
        return new Audit(revision, decks);
    }

    private static void CheckMetadata(JsonElement root, CommanderAuditReport aggregate)
    {
        if (aggregate.Decks is null || aggregate.Decks.Any(row => row is null) ||
            !root.TryGetProperty("schemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number ||
            !schema.TryGetInt32(out var version) || version != aggregate.SchemaVersion ||
            !BooleanMatches(root, "allReady", aggregate.AllReady) || !BooleanMatches(root, "gamesVerified", false) ||
            root.GetProperty("decks").EnumerateArray().Where((row, i) =>
                !BooleanMatches(row, "admitted", aggregate.Decks[i].Admitted)).Any())
            throw new InvalidDataException("The aggregate audit has inconsistent or unsupported metadata.");
    }

    private static bool IsStockManifest(string? id) =>
        string.Equals(id, StockCommanderLists.ExpectedManifestSetId, StringComparison.OrdinalIgnoreCase);

    private static bool BooleanMatches(JsonElement element, string name, bool expected) =>
        element.TryGetProperty(name, out var property) &&
        property.ValueKind == (expected ? JsonValueKind.True : JsonValueKind.False);

    private static Dictionary<(string Deck, int Seats), T> Matrix<T>(IReadOnlyList<T>? rows,
        Func<T, (string Deck, int Seats)> key) where T : class
    {
        var matrix = new Dictionary<(string Deck, int Seats), T>();
        foreach (var row in rows ?? [])
        {
            if (row is null)
                throw new InvalidDataException("The audit matrix has an empty deck row.");
            var table = key(row);
            if (table.Seats is not (2 or 4) || !StockCommanderLists.Names.Contains(table.Deck, StringComparer.Ordinal) ||
                !matrix.TryAdd(table, row))
                throw new InvalidDataException("The audit matrix has an unknown or repeated deck and seat.");
        }
        if (matrix.Count != StockCommanderLists.Names.Count() * 2)
            throw new InvalidDataException("The audit matrix requires all four stock decks at both seat counts.");
        return matrix;
    }

    private static DeckEvidence Reconcile(CommanderAuditRow row, CommanderAuditDetail details)
    {
        if (details.Problems is null || details.Problems.Any(problem => problem is null ||
            (problem.CardName is { } name ? !IsCardName(name) : CommanderAdmission.IsCardRefusal(problem.Kind))))
            throw new InvalidDataException("The private audit has an invalid deck problem.");

        var refused = new Dictionary<string, DeckProblemKind>(StringComparer.Ordinal);
        foreach (var problem in details.Problems)
            if (CommanderAdmission.IsCardRefusal(problem.Kind) && !refused.TryAdd(problem.CardName!, problem.Kind))
                throw new InvalidDataException("The private audit has a repeated card refusal in a deck and seat.");
        var format = details.Problems.Where(problem => !CommanderAdmission.IsCardRefusal(problem.Kind))
            .OrderBy(problem => problem.Kind).ThenBy(problem => problem.CardName, StringComparer.Ordinal).ToArray();
        var counts = details.Problems.GroupBy(problem => problem.Kind)
            .Select(group => new CommanderProblemCount(group.Key, group.Count())).OrderBy(count => count.Kind);
        if (row.Cards != 100 || row.DistinctCards is < 1 or > 100 || refused.Count > row.DistinctCards ||
            row.ProblemCount != details.Problems.Count || row.FormatProblemCount != format.Length ||
            row.DistinctRefusedCards != refused.Count || row.ProblemCounts is null ||
            row.ProblemCounts.Any(count => count is null) ||
            !row.ProblemCounts.OrderBy(count => count.Kind).SequenceEqual(counts))
            throw new InvalidDataException("The aggregate and private audit disagree on deck problem counts.");

        return new DeckEvidence(row.DistinctCards, refused, format);
    }

    private static void CheckTables(CommanderAuditReport aggregate, Dictionary<(string Deck, int Seats), DeckEvidence> decks)
    {
        var seats = new HashSet<int>();
        foreach (var table in aggregate.Tables ?? [])
        {
            if (table is null || table.Seats is not (2 or 4) || !seats.Add(table.Seats) ||
                table.AdmittedDecks != aggregate.Decks.Count(row => row.Seats == table.Seats && row.Admitted) ||
                table.DistinctRefusedCards != decks.Where(pair => pair.Key.Seats == table.Seats)
                    .SelectMany(pair => pair.Value.Refused.Keys).Distinct(StringComparer.Ordinal).Count())
                throw new InvalidDataException("The aggregate and private audit disagree on seat totals.");
        }
        if (seats.Count != 2)
            throw new InvalidDataException("The aggregate audit must include totals for both seat counts.");
    }

    private static async Task<Dictionary<string, string[]>> ReadExpectedRemovalsAsync(Stream input)
    {
        var arms = await CommanderAuditJson.ReadReportAsync<ExpectedArm[]>(input);
        if (arms is null) throw new InvalidDataException("Expected removals must be a JSON array.");
        var expected = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var arm in arms)
        {
            if (arm is null || !StockCommanderLists.Names.Contains(arm.Deck, StringComparer.Ordinal) ||
                arm.Cards is not { Length: > 0 } || arm.Cards.Any(card => !IsCardName(card)) ||
                arm.Cards.Distinct(StringComparer.Ordinal).Count() != arm.Cards.Length ||
                !expected.TryAdd(arm.Deck, arm.Cards.Order(StringComparer.Ordinal).ToArray()))
                throw new InvalidDataException("Expected removals must name stock decks once with unique card names.");
        }
        return expected;
    }

    private static bool IsCardName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name == name.Trim() && !name.Any(char.IsControl);

    private sealed record ExpectedArm(string Deck, string[] Cards);
    private sealed record DeckEvidence(int DistinctCards, Dictionary<string, DeckProblemKind> Refused, CommanderAuditProblem[] Format);
    private sealed record Audit(string Revision, Dictionary<(string Deck, int Seats), DeckEvidence> Decks);
}

public sealed record CommanderAuditInput(string ExpectedRevision, Stream Aggregate, Stream Details);

public sealed record CommanderComparisonResult(CommanderComparisonReport Summary, CommanderComparisonPrivateReport Details);

public sealed record CommanderComparisonReport(string BaseRevision, string CandidateRevision, string ManifestSetId,
    IReadOnlyList<CommanderComparisonRow> Decks, bool? MatchesExpectedRemovals)
{
    public int SchemaVersion => 1;
    public bool GamesVerified => false;
}

public sealed record CommanderComparisonRow(string Deck, int Seats, int BaseRefusedCards, int CandidateRefusedCards,
    int RemovedCards, int AddedCards, int BaseFormatProblems, int CandidateFormatProblems,
    bool FormatChanged, bool? MatchesExpectedRemovals);

public sealed record CommanderComparisonPrivateReport(string BaseRevision, string CandidateRevision, string ManifestSetId,
    IReadOnlyList<CommanderComparisonDetail> Decks);

public sealed record CommanderComparisonDetail(string Deck, int Seats, IReadOnlyList<string> Removed, IReadOnlyList<string> Added,
    IReadOnlyList<CommanderAuditProblem> BaseFormatProblems, IReadOnlyList<CommanderAuditProblem> CandidateFormatProblems);

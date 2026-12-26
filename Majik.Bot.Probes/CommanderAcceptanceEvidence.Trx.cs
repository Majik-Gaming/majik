using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;
using Majik.Core.Game;

namespace Majik.Bot.Probes;

public static partial class CommanderAcceptanceEvidence
{
    public const string RevisionVariable = "MAJIK_COMMANDER_EVIDENCE_REVISION";
    public const string RunVariable = "MAJIK_COMMANDER_EVIDENCE_RUN";
    public const string FixtureVariable = "MAJIK_COMMANDER_PRECON_FILE";

    private const string ObservationPrefix = "MAJIK_COMMANDER_OBSERVATION ";
    private const string TestAssembly = "Majik.Bot.Tests.dll";
    private static readonly XNamespace Trx = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
    private static readonly JsonSerializerOptions ObservationJson = new()
    {
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters =
        {
            new CommanderAuditJson.DeclaredEnumConverter<LeaveReason>(),
            new CommanderAuditJson.DeclaredEnumConverter<CommanderGameFailure>(),
        },
    };

    public static string ObservationLine(CommanderGameObservation observation) =>
        ObservationPrefix + JsonSerializer.Serialize(observation, ObservationJson);

    /// <summary>Validate the fresh TRX from this required run. A refused admission has no game process or TRX.</summary>
    public static CommanderAcceptanceSummary Read(StockCommanderLists stock, CommanderEvidenceIdentity identity,
        CommanderAuditReport admission, Stream? trx = null, int? testExitCode = null)
    {
        var admitted = Admitted(stock, identity, admission);
        var counts = admission.Decks.OrderBy(row => row.Deck, StringComparer.Ordinal).ThenBy(row => row.Seats)
            .Select(row => new CommanderAdmissionCount(row.Deck, row.Seats, row.ProblemCount, row.FormatProblemCount, row.DistinctRefusedCards))
            .ToArray();
        if (!admitted)
        {
            if (trx is not null || testExitCode is not null)
                throw new InvalidDataException("A refused admission must have no game results.");
            return new(identity, CommanderAcceptanceOutcome.AdmissionBlocked, 0, 0, 0, 0, counts, []);
        }

        var cases = Cases(stock).ToDictionary(game => game.TestName,
            game => Seeds.Select(seed => new NamedCommanderGame(null, seed, game.DeckOrder)).ToArray(), StringComparer.Ordinal);
        var executedCases = cases.Count;
        var results = ReadGames(identity, trx, testExitCode, cases, orderBySeed: true);
        var failures = results.SelectMany(game => game.Failures).GroupBy(kind => kind).OrderBy(group => group.Key)
            .Select(group => new CommanderFailureCount(group.Key, group.Count())).ToArray();
        var outcome = failures.Length == 0 ? CommanderAcceptanceOutcome.Verified : CommanderAcceptanceOutcome.GameplayFailed;
        return new(identity, outcome, executedCases, results.Count, results.Count(game => game.Winner is not null and not "draw"),
            results.Count(game => game.Winner == "draw"), counts, failures);
    }

    public static NamedCommanderReport? ReadNamed(NamedCommanderAcceptance plan, string revision, string run,
        Stream? trx = null, int? testExitCode = null) =>
        ReadNamed(plan, plan.Identity(revision, run), plan.Admission(Core.CardData.EmbeddedCardRepository.Shared), trx, testExitCode);

    internal static NamedCommanderReport? ReadNamed(NamedCommanderAcceptance plan, CommanderEvidenceIdentity identity,
        CommanderAdmissionCount[] admission, Stream? trx = null, int? testExitCode = null)
    {
        if (admission.Any(row => row.Problems > 0))
        {
            if (trx is not null || testExitCode is not null)
                throw new InvalidDataException("A refused admission must have no game results.");
            return new(identity, plan.Selected, CommanderAcceptanceOutcome.AdmissionBlocked, admission, []);
        }
        if (trx is null && testExitCode is null) return null;

        var cases = new Dictionary<string, NamedCommanderGame[]>(StringComparer.Ordinal)
        {
            [NamedCommanderAcceptance.TestName] = plan.Games.ToArray(),
        };
        var games = ReadGames(identity, trx, testExitCode, cases, orderBySeed: false);
        var outcome = games.Any(game => game.Failures.Count > 0)
            ? CommanderAcceptanceOutcome.GameplayFailed : CommanderAcceptanceOutcome.Verified;
        return new(identity, plan.Selected, outcome, admission, games.ToArray());
    }

    private static List<NamedCommanderResult> ReadGames(CommanderEvidenceIdentity identity, Stream? trx, int? testExitCode,
        Dictionary<string, NamedCommanderGame[]> remaining, bool orderBySeed)
    {
        if (trx is null || testExitCode is not (0 or 1))
            throw new InvalidDataException("An admitted run requires its completed game test results.");

        using var reader = XmlReader.Create(trx, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 16_000_000,
        });
        var document = XDocument.Load(reader);
        if (document.Root is not { } root || root.Name != Trx + "TestRun")
            throw new InvalidDataException("The game results are not a VSTest TRX run.");
        var results = One(root, "Results").Elements().ToArray();
        var definitions = One(root, "TestDefinitions").Elements().ToArray();
        var entries = One(root, "TestEntries").Elements().ToArray();
        if (results.Length != remaining.Count || definitions.Length != remaining.Count || entries.Length != remaining.Count
            || root.Descendants(Trx + "UnitTestResult").Count() != results.Length || root.Descendants(Trx + "InnerResults").Any())
            throw new InvalidDataException("The TRX must contain exactly the required cases.");

        var testIds = new HashSet<Guid>();
        var executionIds = new HashSet<Guid>();
        var games = new List<NamedCommanderResult>();
        var passed = 0;
        foreach (var result in results)
        {
            if (result.Name != Trx + "UnitTestResult"
                || (string?)result.Attribute("testName") is not { } name || !remaining.Remove(name, out var expected)
                || !Guid.TryParse((string?)result.Attribute("testId"), out var testId) || testId == Guid.Empty || !testIds.Add(testId)
                || !Guid.TryParse((string?)result.Attribute("executionId"), out var execution) || execution == Guid.Empty
                || !executionIds.Add(execution) || (string?)result.Attribute("outcome") is not ("Passed" or "Failed"))
                throw new InvalidDataException("The TRX contains an unexpected, skipped, or duplicate stock case.");
            RequireDefinition(definitions, entries, testId, execution, name);
            if ((string?)result.Attribute("outcome") == "Passed" && result.Descendants(Trx + "ErrorInfo").Any())
                throw new InvalidDataException("A passed stock case contains error details.");

            var observed = ReadObservations(One(One(result, "Output"), "StdOut").Value, expected.Length);
            if (orderBySeed) Array.Sort(observed, (a, b) => a.Seed.CompareTo(b.Seed));
            if (observed.Length != expected.Length)
                throw new InvalidDataException("The case must contain every required game observation.");

            var failed = false;
            foreach (var (game, match) in observed.Zip(expected))
            {
                if (game.Identity != identity || game.Seed != match.Seed || game.DeckOrder is null
                    || !game.DeckOrder.SequenceEqual(match.DeckOrder) || game.Standing is null || game.Faults is null
                    || game.Faults.Any(kind => kind > CommanderGameFailure.OtherFault))
                    throw new InvalidDataException("A game observation has a stale identity, unexpected table, or invalid fields.");
                var gameFailures = Failures(game);
                failed |= gameFailures.Count > 0;
                var starter = Enumerable.Range(0, match.DeckOrder.Length).Select(Seat).Contains(game.Starter) ? game.Starter : "";
                games.Add(new NamedCommanderResult(match.Deck, game.Seed, match.DeckOrder, starter,
                    gameFailures.Count == 0 ? game.Winner : null, game.Turns, gameFailures));
            }

            if (failed != ((string?)result.Attribute("outcome") == "Failed"))
                throw new InvalidDataException("The case result does not match its game observations.");
            if (!failed) passed++;
        }

        var failedCases = results.Length - passed;
        RequireCompletedRun(One(root, "ResultSummary"), results.Length, passed, failedCases, testExitCode.Value);
        return games;
    }

    private static CommanderGameObservation[] ReadObservations(string output, int count)
    {
        using var lines = new StringReader(output);
        var observations = new List<CommanderGameObservation>(count);
        while (lines.ReadLine() is { } line)
        {
            var text = line.AsSpan().TrimStart();
            if (!text.StartsWith(ObservationPrefix, StringComparison.Ordinal)) continue;
            if (observations.Count == count)
                throw new InvalidDataException("The stock case has extra game observations.");
            var observation = JsonSerializer.Deserialize<CommanderGameObservation>(text[ObservationPrefix.Length..], ObservationJson);
            observations.Add(observation ?? throw new InvalidDataException("A stock game observation is empty."));
        }
        return [.. observations];
    }

    private static void RequireDefinition(XElement[] definitions, XElement[] entries, Guid testId, Guid executionId,
        string testName)
    {
        if (definitions.Where(definition => UsesId(definition, "id", testId)).Take(2).ToArray() is not [var match]
            || match.Name != Trx + "UnitTest" || (string?)match.Attribute("name") != testName
            || !UsesId(One(match, "Execution"), "id", executionId)
            || entries.Count(entry => entry.Name == Trx + "TestEntry" && UsesId(entry, "testId", testId)
                && UsesId(entry, "executionId", executionId)) != 1)
            throw new InvalidDataException("A stock game result does not have its test definition.");
        var method = One(match, "TestMethod");
        if ((string?)method.Attribute("className") != TestClass
            || (string?)method.Attribute("name") != testName[(TestClass.Length + 1)..].Split('(')[0])
            throw new InvalidDataException("The TRX definition names a different test method.");
        var storage = ((string?)match.Attribute("storage"))?.Replace('\\', '/');
        var codeBase = ((string?)method.Attribute("codeBase"))?.Replace('\\', '/');
        if (storage is null || !string.Equals(storage, codeBase, StringComparison.OrdinalIgnoreCase)
            || !storage[(storage.LastIndexOf('/') + 1)..].Equals(TestAssembly, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The stock test method belongs to a different assembly.");
    }

    private static bool UsesId(XElement element, string attribute, Guid id) =>
        Guid.TryParse((string?)element.Attribute(attribute), out var actual) && actual == id;

    private static void RequireCompletedRun(XElement summary, int total, int passed, int failed, int testExitCode)
    {
        var outcome = (string?)summary.Attribute("outcome");
        var counters = One(summary, "Counters");
        if ((failed == 0 ? outcome != "Completed" : outcome is not ("Completed" or "Failed"))
            || testExitCode != (failed == 0 ? 0 : 1) || Counter("total") != total || Counter("executed") != total
            || Counter("passed") != passed || Counter("failed") != failed)
            throw new InvalidDataException("The TRX summary does not describe the completed game run.");

        foreach (var counter in new[] { "error", "timeout", "aborted", "inconclusive", "passedButRunAborted", "notRunnable",
                     "notExecuted", "disconnected", "warning", "completed", "inProgress", "pending" })
            if (Counter(counter) != 0) throw new InvalidDataException("The TRX describes an incomplete game run.");
        if (failed == 0 && summary.Descendants(Trx + "ErrorInfo").Any())
            throw new InvalidDataException("A passed stock run contains error details.");
        if (summary.Descendants(Trx + "RunInfo").Any(info => (string?)info.Attribute("outcome") is not ("Warning" or "Informational")))
            throw new InvalidDataException("The TRX contains a failed or aborted run record.");

        int Counter(string name) => int.TryParse((string?)counters.Attribute(name), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value : throw new InvalidDataException("The TRX has invalid run counters.");
    }

    private static XElement One(XElement parent, string name) =>
        parent.Elements(Trx + name).Take(2).ToArray() is [var element] ? element
            : throw new InvalidDataException("The TRX has a missing or duplicate element.");
}

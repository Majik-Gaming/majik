using System.Text.Json;
using Majik.Bot.Probes;
using Majik.Console.Commands;
using Majik.Core.Rules;
using Xunit;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class CommanderAuditCompareCommandTests
{
    private const string Baseline = "0123456789abcdef0123456789abcdef01234567";
    private const string Candidate = "abcdef0123abcdef0123abcdef0123abcdef0123";
    private const string FocusDeck = "Animated Army";
    private const string RemovedCard = "Private Fixture Removal";
    private const string RefusedCard = "Private Fixture Retained";
    private const string PreviousAggregate = "previous aggregate";
    private const string PreviousDetails = "previous details";

    [Theory]
    [InlineData("missing revision")]
    [InlineData("duplicate option")]
    [InlineData("missing input")]
    [InlineData("malformed input")]
    [InlineData("different JSON schema")]
    [InlineData("same input and output")]
    [InlineData("same outputs")]
    public async Task InvalidComparisonLeavesPriorOutputsAndInputsIntact(string failure)
    {
        var folder = Directory.CreateTempSubdirectory("majik-commander-compare-");
        var input = Path.Combine(folder.FullName, "private-input.json");
        var summary = Path.Combine(folder.FullName, "aggregate.json");
        var details = Path.Combine(folder.FullName, "private-output.json");
        const string previousAggregate = "previous aggregate";
        const string previousDetails = "previous details";
        const string privateName = "Private Fixture Card";
        var content = failure == "different JSON schema" ? "{\"unrecognized\":\"" + privateName + "\"}" : privateName;
        try
        {
            if (failure != "missing input") await File.WriteAllTextAsync(input, content);
            await File.WriteAllTextAsync(summary, previousAggregate);
            await File.WriteAllTextAsync(details, previousDetails);
            var revision = new string('f', 40);
            string[] args =
            [
                "--base-report", input, "--base-details", input, "--expect-base-revision", revision,
                "--candidate-report", input, "--candidate-details", input, "--expect-candidate-revision", revision,
                "--out", failure == "same input and output" ? input : summary,
                "--details-out", failure == "same outputs" ? summary : details,
            ];
            if (failure == "missing revision") args = [.. args[..10], .. args[12..]];
            if (failure == "duplicate option") args = [.. args, "--out", summary];
            using var output = new StringWriter();
            using var error = new StringWriter();
            Assert.Equal(2, await CommanderAuditCompareCommand.RunAsync(args, output, error));
            Assert.Empty(output.ToString());
            Assert.NotEmpty(error.ToString());
            Assert.DoesNotContain(privateName, error.ToString(), StringComparison.Ordinal);
            Assert.DoesNotContain(folder.FullName, error.ToString(), StringComparison.Ordinal);
            Assert.Equal(previousAggregate, await File.ReadAllTextAsync(summary));
            Assert.Equal(previousDetails, await File.ReadAllTextAsync(details));
            if (File.Exists(input)) Assert.Equal(content, await File.ReadAllTextAsync(input));
        }
        finally
        {
            File.Delete(input);
            File.Delete(summary);
            File.Delete(details);
            folder.Delete();
        }
    }

    [Theory]
    [InlineData("unchanged format", 1)]
    [InlineData("aggregate kind combination", 2)]
    [InlineData("private kind combination", 2)]
    [InlineData("aggregate numeric kind", 2)]
    [InlineData("private lowercase kind", 2)]
    [InlineData("duplicate refusal same kind", 2)]
    [InlineData("duplicate refusal mixed kinds", 2)]
    [InlineData("malformed aggregate property", 2)]
    [InlineData("malformed aggregate string", 2)]
    [InlineData("malformed private property", 2)]
    [InlineData("malformed expectation property", 2)]
    [InlineData("same SHA different cards", 2)]
    [InlineData("same SHA different kinds", 2)]
    [InlineData("same SHA different format", 2)]
    [InlineData("same SHA identical", 0)]
    [InlineData("valid removal", 0)]
    public async Task CompleteComparisonInputsRespectEvidenceAndPublicationRules(string scenario, int exitCode)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var folder = Directory.CreateTempSubdirectory("majik-commander-compare-evidence-");
        try
        {
            var sameRevision = scenario.StartsWith("same SHA", StringComparison.Ordinal);
            var sameCards = sameRevision && scenario != "same SHA different cards";
            var candidateRevision = sameRevision ? Baseline.ToUpperInvariant() : Candidate;
            var baseline = BuildEvidence(Baseline, [new(DeckProblemKind.NotImplemented, RemovedCard), new(DeckProblemKind.NotPlayable, RefusedCard)],
                includesFormat: scenario is "unchanged format" or "same SHA different format");
            var candidateProblems = new List<CommanderAuditProblem> { new(DeckProblemKind.NotPlayable, RefusedCard) };
            if (sameCards) candidateProblems.Add(new(DeckProblemKind.NotImplemented, RemovedCard));
            if (scenario == "same SHA different kinds") candidateProblems[0] = new(DeckProblemKind.NotImplemented, RefusedCard);
            if (scenario == "duplicate refusal same kind") candidateProblems.Add(new(DeckProblemKind.NotPlayable, RefusedCard));
            if (scenario == "duplicate refusal mixed kinds") candidateProblems.Add(new(DeckProblemKind.NotImplemented, RefusedCard));
            var candidate = BuildEvidence(candidateRevision, candidateProblems, includesFormat: scenario == "unchanged format");
            var expectation = sameCards ? "[]" : JsonSerializer.Serialize(new[] { new { deck = FocusDeck, cards = new[] { RemovedCard } } });
            var newAggregate = candidate.Aggregate;
            var newPrivate = candidate.Private;
            const string compoundKind = "\"InvalidEntry, NotImplemented\""; // The generic converter combined these into NotPlayable.
            switch (scenario)
            {
                case "aggregate kind combination":
                    newAggregate = newAggregate.Replace("\"NotPlayable\"", compoundKind, StringComparison.Ordinal);
                    break;
                case "private kind combination":
                    newPrivate = newPrivate.Replace("\"NotPlayable\"", compoundKind, StringComparison.Ordinal);
                    break;
                case "aggregate numeric kind":
                    newAggregate = newAggregate.Replace("\"NotPlayable\"", "9", StringComparison.Ordinal);
                    break;
                case "private lowercase kind":
                    newPrivate = newPrivate.Replace("\"NotPlayable\"", "\"notplayable\"", StringComparison.Ordinal);
                    break;
                case "malformed aggregate property":
                    newAggregate = "{\"\\uD800\":0," + newAggregate[1..];
                    break;
                case "malformed aggregate string":
                    newAggregate = newAggregate.Replace(candidateRevision, "\\uDC00", StringComparison.Ordinal);
                    break;
                case "malformed private property":
                    newPrivate = "{\"\\uD800\":0," + newPrivate[1..];
                    break;
                case "malformed expectation property":
                    expectation = expectation.Replace("\"deck\"", "\"\\uD800\"", StringComparison.Ordinal);
                    break;
            }

            var aggregatePath = await WriteAsync("comparison.json", PreviousAggregate);
            var detailsPath = await WriteAsync("private-comparison.json", PreviousDetails);
            string[] args =
            [
                "--base-report", await WriteAsync("base.json", baseline.Aggregate),
                "--base-details", await WriteAsync("base-private.json", baseline.Private),
                "--expect-base-revision", Baseline,
                "--candidate-report", await WriteAsync("candidate.json", newAggregate),
                "--candidate-details", await WriteAsync("candidate-private.json", newPrivate),
                "--expect-candidate-revision", candidateRevision,
                "--expect-removals", await WriteAsync("expected.json", expectation),
                "--out", aggregatePath,
                "--details-out", detailsPath,
            ];

            Assert.Equal(exitCode, await CommanderAuditCompareCommand.RunAsync(args, output, error));
            Assert.DoesNotContain("Private Fixture", output.ToString() + error, StringComparison.Ordinal);
            Assert.DoesNotContain(folder.FullName, output.ToString() + error, StringComparison.Ordinal);
            var actualAggregate = await File.ReadAllTextAsync(aggregatePath);
            var actualDetails = await File.ReadAllTextAsync(detailsPath);
            if (exitCode == 2)
            {
                Assert.Empty(output.ToString());
                Assert.NotEmpty(error.ToString());
                Assert.Equal(PreviousAggregate, actualAggregate);
                Assert.Equal(PreviousDetails, actualDetails);
            }
            else
            {
                using var comparison = JsonDocument.Parse(actualAggregate);
                Assert.Equal(exitCode == 0, comparison.RootElement.GetProperty("matchesExpectedRemovals").GetBoolean());
                Assert.DoesNotContain("Private Fixture", actualAggregate, StringComparison.Ordinal);
                if (scenario != "same SHA identical")
                    Assert.Contains(RemovedCard, actualDetails, StringComparison.Ordinal);
                if (scenario == "unchanged format")
                {
                    var formatRows = comparison.RootElement.GetProperty("decks").EnumerateArray()
                        .Where(row => row.GetProperty("baseFormatProblems").GetInt32() > 0).ToArray();
                    Assert.Equal(2, formatRows.Length);
                    Assert.All(formatRows, row =>
                    {
                        Assert.False(row.GetProperty("matchesExpectedRemovals").GetBoolean());
                        Assert.False(row.GetProperty("formatChanged").GetBoolean());
                    });
                }
            }

            async Task<string> WriteAsync(string leaf, string content)
            {
                var path = Path.Combine(folder.FullName, leaf);
                await File.WriteAllTextAsync(path, content);
                return path;
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static (string Aggregate, string Private) BuildEvidence(string revision,
        IReadOnlyList<CommanderAuditProblem> focusProblems, bool includesFormat)
    {
        string[] decks = [FocusDeck, "Reign of Dragons", "Temur Roar", "Tramplesaurus Rex"];
        int[] seats = [2, 4];
        var details = (from deck in decks from seat in seats
                       select new CommanderAuditDetail(deck, seat, deck == FocusDeck ? focusProblems :
                           includesFormat && deck == "Reign of Dragons" ? [new(DeckProblemKind.DeckSize, null)] : [])).ToArray();
        var rows = details.Select(row => new CommanderAuditRow(row.Deck, row.Seats, 100, 80, row.Problems.Count,
            row.Problems.Count(problem => problem.Kind == DeckProblemKind.DeckSize), Refused(row.Problems),
            row.Problems.GroupBy(problem => problem.Kind).Select(group => new CommanderProblemCount(group.Key, group.Count())).ToArray()))
            .ToArray();
        var tables = seats.Select(seat => new CommanderAuditTable(seat, rows.Count(row => row.Seats == seat && row.Admitted),
            Refused(details.Where(row => row.Seats == seat).SelectMany(row => row.Problems)))).ToArray();
        var manifest = StockCommanderLists.ExpectedManifestSetId;
        var json = CommanderAuditJson.Reports;
        return (JsonSerializer.Serialize(new CommanderAuditReport(revision, manifest, rows, tables), json),
            JsonSerializer.Serialize(new CommanderAuditPrivateReport(revision, manifest, details), json));

        static int Refused(IEnumerable<CommanderAuditProblem> problems) =>
            problems.Where(problem => problem.Kind is DeckProblemKind.NotImplemented or DeckProblemKind.NotPlayable)
                .Select(problem => problem.CardName).Distinct(StringComparer.Ordinal).Count();
    }
}

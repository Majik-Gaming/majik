using System.Text.Json;
using Majik.Bot.Probes;

namespace Majik.Console.Commands;

internal static class CommanderAuditCompareCommand
{
    internal const string HelpText =
        "commander-audit-compare --base-report <aggregate.json> --base-details <local.json> --expect-base-revision <full SHA>" +
        " --candidate-report <aggregate.json> --candidate-details <local.json> --expect-candidate-revision <full SHA>" +
        " --out <comparison.json> [--details-out <local.json>] [--expect-removals <local.json>]";

    internal static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error)
    {
        if (args is ["--help"])
        {
            output.WriteLine(HelpText);
            return 0;
        }

        try
        {
            var options = Parse(args);
            await using var baseAggregate = File.OpenRead(options.Base.Aggregate);
            await using var baseDetails = File.OpenRead(options.Base.Details);
            await using var candidateAggregate = File.OpenRead(options.Candidate.Aggregate);
            await using var candidateDetails = File.OpenRead(options.Candidate.Details);
            await using var expectation = options.Expectation is { } path ? File.OpenRead(path) : null;
            var comparison = await CommanderAdmissionComparison.CompareAsync(
                new CommanderAuditInput(options.Base.Revision, baseAggregate, baseDetails),
                new CommanderAuditInput(options.Candidate.Revision, candidateAggregate, candidateDetails), expectation);
            var json = CommanderAuditJson.Reports;
            var privateReport = options.PrivateOutput is { } local
                ? (local, JsonSerializer.SerializeToUtf8Bytes(comparison.Details, json))
                : ((string, byte[])?)null;
            await CommanderAuditCommand.PublishReportsAsync(options.Output,
                JsonSerializer.SerializeToUtf8Bytes(comparison.Summary, json), privateReport);
            if (comparison.Summary.MatchesExpectedRemovals == false)
            {
                error.WriteLine("The comparison has format problems or does not match the expected removals. See the comparison report.");
                return 1;
            }
            output.WriteLine("Compared stock Commander admission at two and four seats.");
            return 0;
        }
        catch (InvalidDataException e)
        {
            error.WriteLine(e.Message);
        }
        catch (JsonException)
        {
            error.WriteLine("The audit reports or expected removals contain invalid JSON.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            error.WriteLine("Could not read the comparison inputs or write the requested reports.");
        }
        error.WriteLine(HelpText);
        return 2;
    }

    private static Options Parse(string[] args)
    {
        string[] required =
        [
            "--base-report", "--base-details", "--expect-base-revision",
            "--candidate-report", "--candidate-details", "--expect-candidate-revision", "--out",
        ];
        var values = CommanderAuditCommand.ReadOptions(args, [.. required, "--details-out", "--expect-removals"]);
        if (required.Any(option => !values.ContainsKey(option)))
            throw new InvalidDataException("Both audit report pairs, their expected revisions, and the aggregate output are required.");

        string FullPath(string option) => Path.GetFullPath(values[option]);
        string? OptionalPath(string option) => values.ContainsKey(option) ? FullPath(option) : null;
        var baseline = new Input(FullPath("--base-report"), FullPath("--base-details"), values["--expect-base-revision"]);
        var candidate = new Input(FullPath("--candidate-report"), FullPath("--candidate-details"), values["--expect-candidate-revision"]);
        var options = new Options(baseline, candidate, FullPath("--out"), OptionalPath("--details-out"), OptionalPath("--expect-removals"));
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        string?[] inputs = [baseline.Aggregate, baseline.Details, candidate.Aggregate, candidate.Details, options.Expectation];
        if (comparer.Equals(options.Output, options.PrivateOutput) || inputs.Contains(options.Output, comparer) ||
            (options.PrivateOutput is { } local && inputs.Contains(local, comparer)))
            throw new InvalidDataException("Each output must use a distinct path from all inputs and the other output.");
        return options;
    }

    private sealed record Input(string Aggregate, string Details, string Revision);
    private sealed record Options(Input Base, Input Candidate, string Output, string? PrivateOutput, string? Expectation);
}

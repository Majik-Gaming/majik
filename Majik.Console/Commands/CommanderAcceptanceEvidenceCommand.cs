using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using Majik.Bot.Probes;

namespace Majik.Console.Commands;

/// <summary>Validates private admission and test artifacts and writes one publishable summary.</summary>
internal static class CommanderAcceptanceEvidenceCommand
{
    internal const string HelpText = "commander-acceptance-evidence --fixture <file> --expect-revision <full SHA> "
        + "--run-id <guid> --admission <file> --out <file> [--trx <file> --test-exit <0|1>]";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is ["--help"])
        {
            System.Console.Out.WriteLine(HelpText);
            return 0;
        }

        try
        {
            var options = Parse(args);
            var revision = CommanderAuditRevision.Require(options.Revision, typeof(CommanderAcceptanceEvidenceCommand).Assembly);
            var stock = await StockCommanderLists.ReadAsync(options.Fixture);
            var identity = new CommanderEvidenceIdentity(revision, stock.ManifestSetId, options.RunId);
            await using var admissionFile = File.OpenRead(options.Admission);
            using var document = await JsonDocument.ParseAsync(admissionFile, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var schema)
                || schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version != 1
                || !root.TryGetProperty("gamesVerified", out var verified) || verified.ValueKind != JsonValueKind.False)
                throw new InvalidDataException();
            var admission = root.Deserialize<CommanderAuditReport>(Json) ?? throw new InvalidDataException();
            await using var trx = options.Trx is { } path ? File.OpenRead(path) : null;
            var report = CommanderAcceptanceEvidence.Read(stock, identity, admission, trx, options.ExitCode);
            RequireAdmissionFlags(root, admission);
            await CommanderAuditCommand.PublishReportsAsync(options.Output, JsonSerializer.SerializeToUtf8Bytes(report, Json), privateReport: null);
            return report.ExitCode;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or JsonException or XmlException
            or ArgumentException or NotSupportedException or InvalidOperationException)
        {
            System.Console.Error.WriteLine("Could not verify or publish current Commander acceptance evidence.");
            System.Console.Error.WriteLine(HelpText);
            return 2;
        }
    }

    internal static void RequireAdmissionFlags(JsonElement root, CommanderAuditReport admission)
    {
        if (!FlagMatches(root, "allReady", admission.AllReady)
            || !root.GetProperty("decks").EnumerateArray().Zip(admission.Decks)
                .All(pair => FlagMatches(pair.First, "admitted", pair.Second.Admitted)))
            throw new InvalidDataException("The serialized admission flags disagree with the deck rows.");
    }

    private static bool FlagMatches(JsonElement element, string name, bool expected) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == (expected ? JsonValueKind.True : JsonValueKind.False);

    private static Options Parse(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
            if (args[i] is not ("--fixture" or "--expect-revision" or "--run-id" or "--admission" or "--out" or "--trx" or "--test-exit")
                || i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal)
                || !values.TryAdd(args[i], args[i + 1]))
                throw new InvalidDataException();

        if (!values.TryGetValue("--fixture", out var fixture) || !values.TryGetValue("--expect-revision", out var revision)
            || !values.TryGetValue("--run-id", out var run) || !values.TryGetValue("--admission", out var admission)
            || !values.TryGetValue("--out", out var output))
            throw new InvalidDataException();
        values.TryGetValue("--trx", out var trx);
        values.TryGetValue("--test-exit", out var exit);
        int? exitCode = exit switch { "0" => 0, "1" => 1, null => null, _ => throw new InvalidDataException() };
        if ((trx is null) != (exitCode is null)) throw new InvalidDataException();

        var paths = new Options(Path.GetFullPath(fixture), revision, run, Path.GetFullPath(admission), Path.GetFullPath(output),
            trx is null ? null : Path.GetFullPath(trx), exitCode);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        string?[] inputsAndOutput = [paths.Fixture, paths.Admission, paths.Output, paths.Trx];
        if (inputsAndOutput.Distinct(comparer).Count() != inputsAndOutput.Length) throw new InvalidDataException();
        return paths;
    }

    private sealed record Options(string Fixture, string Revision, string RunId, string Admission, string Output, string? Trx, int? ExitCode);
}

using System.Text.Json;
using System.Text.Json.Serialization;
using Majik.Bot.Probes;
using Majik.Core.CardData;

namespace Majik.Console.Commands;

internal static class CommanderAuditCommand
{
    internal const string HelpText =
        "commander-audit --fixture <file> --expect-revision <full SHA> --out <aggregate.json> [--details-out <local.json>]";

    private static readonly JsonSerializerOptions ReportJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    internal static Task<int> RunAsync(string[] args) => RunAsync(args, System.Console.Out, System.Console.Error);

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
            var revision = CommanderAuditRevision.Require(options.Revision, typeof(CommanderAuditCommand).Assembly);
            var stock = await StockCommanderLists.ReadAsync(options.Fixture);
            var audit = CommanderAdmission.Audit(stock, revision, EmbeddedCardRepository.Shared);
            if (options.Details is { } details)
                await WriteAsync(details, new { audit.Summary.SourceRevision, audit.Summary.ManifestSetId, Decks = audit.Details });
            await WriteAsync(options.Output, audit.Summary);
            output.WriteLine(audit.Summary.AllReady ? "All four stock decks are admitted at two and four seats."
                : "One or more stock decks are blocked. See the admission report.");
            return audit.Summary.AllReady ? 0 : 1;
        }
        catch (InvalidDataException e)
        {
            return Invalid(error, e.Message);
        }
        catch (JsonException)
        {
            return Invalid(error, "The fixture must be a JSON array of stock decks and deck entries.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Invalid(error, "Could not read the fixture or write the requested report.");
        }
        catch (InvalidOperationException)
        {
            return Invalid(error, "The engine could not complete the admission audit.");
        }
    }

    private static Options Parse(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (args[i] is not ("--fixture" or "--expect-revision" or "--out" or "--details-out") ||
                i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal) ||
                !values.TryAdd(args[i], args[i + 1]))
                throw new InvalidDataException("Provide each option once with its value.");
        }

        if (!values.TryGetValue("--fixture", out var fixture) || !values.TryGetValue("--out", out var output) ||
            !values.TryGetValue("--expect-revision", out var revision))
            throw new InvalidDataException("The fixture, expected revision, and aggregate output are required.");

        var paths = new Options(Path.GetFullPath(fixture), revision, Path.GetFullPath(output),
            values.TryGetValue("--details-out", out var details) ? Path.GetFullPath(details) : null);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        if (comparer.Equals(paths.Fixture, paths.Output) || comparer.Equals(paths.Fixture, paths.Details) ||
            comparer.Equals(paths.Output, paths.Details))
            throw new InvalidDataException("The fixture and each output must use distinct paths.");
        return paths;
    }

    private static async Task WriteAsync<T>(string path, T report)
    {
        var folder = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(folder);
        var temporary = Path.Combine(folder, Path.GetRandomFileName());
        try
        {
            await File.WriteAllBytesAsync(temporary, JsonSerializer.SerializeToUtf8Bytes(report, ReportJson));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static int Invalid(TextWriter error, string message)
    {
        error.WriteLine(message);
        error.WriteLine(HelpText);
        return 2;
    }

    private sealed record Options(string Fixture, string Revision, string Output, string? Details);
}

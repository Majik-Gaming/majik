using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Majik.Bot.Probes;
using Majik.Core.CardData;

namespace Majik.Console.Commands;

internal static class CommanderAuditCommand
{
    internal const string HelpText =
        "commander-audit --fixture <file> --expect-revision <full SHA> --out <aggregate.json> [--details-out <local.json>]";

    [MethodImpl(MethodImplOptions.NoInlining)]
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
            var aggregate = JsonSerializer.SerializeToUtf8Bytes(audit.Summary, CommanderAuditJson.Reports);
            var privateReport = options.Details is { } details
                ? (details, JsonSerializer.SerializeToUtf8Bytes(
                    new CommanderAuditPrivateReport(audit.Summary.SourceRevision, audit.Summary.ManifestSetId, audit.Details),
                    CommanderAuditJson.Reports))
                : ((string, byte[])?)null;
            await PublishReportsAsync(options.Output, aggregate, privateReport);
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
        var values = ReadOptions(args, "--fixture", "--expect-revision", "--out", "--details-out");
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

    internal static Dictionary<string, string> ReadOptions(string[] args, params string[] allowed)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (!allowed.Contains(args[i], StringComparer.Ordinal) ||
                i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal) ||
                !values.TryAdd(args[i], args[i + 1]))
                throw new InvalidDataException("Provide each option once with its value.");
        }
        return values;
    }

    internal static async Task PublishReportsAsync(string output, byte[] aggregate, (string Path, byte[] Bytes)? privateReport)
    {
        using var report = await StagedReport.CreateAsync(output, aggregate);
        if (privateReport is not { } local)
        {
            using var publication = ReportLock.Acquire(output);
            report.Publish();
            return;
        }

        using var details = await StagedReport.CreateAsync(local.Path, local.Bytes);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var firstIsPublic = comparer.Compare(output, local.Path) < 0;
        using var first = ReportLock.Acquire(firstIsPublic ? output : local.Path);
        using var second = ReportLock.Acquire(firstIsPublic ? local.Path : output);

        details.PublishWithBackup();
        try
        {
            report.Publish();
        }
        catch
        {
            details.Restore();
            throw;
        }
    }

    // Hold both destinations in a consistent order until publication or rollback finishes.
    private sealed class ReportLock(Mutex mutex) : IDisposable
    {
        public static ReportLock Acquire(string path)
        {
            var key = OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
            var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            var mutex = new Mutex(false, $"majik-commander-audit-{id}");
            try
            {
                try { mutex.WaitOne(); }
                catch (AbandonedMutexException) { } // The abandoned mutex is now owned by this thread.
                return new ReportLock(mutex);
            }
            catch
            {
                mutex.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    private sealed class StagedReport(string destination, string temporary) : IDisposable
    {
        private string? _backup;

        public static async Task<StagedReport> CreateAsync(string destination, byte[] content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            var staged = new StagedReport(destination, Sibling(destination));
            try
            {
                await File.WriteAllBytesAsync(staged.Temporary, content);
                return staged;
            }
            catch
            {
                staged.Dispose();
                throw;
            }
        }

        private string Temporary => temporary;

        private static string Sibling(string destination) =>
            Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());

        public void Publish() => File.Move(temporary, destination, overwrite: true);

        public void PublishWithBackup()
        {
            if (!File.Exists(destination))
            {
                File.Move(temporary, destination);
                return;
            }

            _backup = Sibling(destination);
            File.Replace(temporary, destination, _backup);
        }

        public void Restore()
        {
            if (_backup is not { } backup)
            {
                File.Delete(destination);
                return;
            }

            // Keep the recovery file if an external writer prevents restoration.
            _backup = null;
            File.Move(backup, destination, overwrite: true);
        }

        public void Dispose()
        {
            DeleteTemporary(temporary);
            if (_backup is { } backup) DeleteTemporary(backup);
        }

        private static void DeleteTemporary(string path)
        {
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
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

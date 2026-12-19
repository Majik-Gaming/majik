using System.Diagnostics;
using System.Reflection;
using Majik.Console.Commands;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class CommanderAuditCommandTests
{
    [Fact]
    public async Task MissingFixtureArgumentsCannotProduceAReport()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(2, await CommanderAuditCommand.RunAsync([], output, error));
        Assert.Empty(output.ToString());
        Assert.Contains("The fixture, expected revision, and aggregate output are required.", error.ToString());
    }

    [Theory]
    [InlineData("mismatched build")]
    [InlineData("missing fixture")]
    [InlineData("invalid fixture")]
    [InlineData("overlapping paths")]
    public async Task InvalidInputDoesNotOverwritePreviousEvidence(string failure)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var folder = Directory.CreateTempSubdirectory("majik-commander-audit-");
        var fixture = Path.Combine(folder.FullName, "fixture.json");
        var report = Path.Combine(folder.FullName, "report.json");
        const string previous = "previous evidence";
        var version = typeof(CommanderAuditCommand).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        var revision = version[(version.IndexOf('+') + 1)..];
        await File.WriteAllTextAsync(report, previous);
        try
        {
            if (failure == "invalid fixture") await File.WriteAllTextAsync(fixture, "{ malformed JSON");
            if (failure == "mismatched build") revision = new string('0', 40);
            var requested = failure == "overlapping paths" ? report : fixture;
            Assert.Equal(2, await CommanderAuditCommand.RunAsync(
                ["--fixture", requested, "--expect-revision", revision, "--out", report], output, error));
            Assert.Equal(previous, await File.ReadAllTextAsync(report));
            Assert.Empty(output.ToString());
            Assert.NotEmpty(error.ToString());
        }
        finally
        {
            File.Delete(fixture);
            File.Delete(report);
            folder.Delete();
        }
    }

    [Theory]
    [InlineData("missing revision")]
    [InlineData("short revision")]
    [InlineData("malformed revision")]
    [InlineData("unknown option")]
    [InlineData("duplicate option")]
    [InlineData("missing option value")]
    public async Task LauncherArgumentErrorsLeavePreviousEvidenceUntouched(string failure)
    {
        var folder = Directory.CreateTempSubdirectory("majik-commander-audit-cli-");
        var report = Path.Combine(folder.FullName, "report.json");
        var details = Path.Combine(folder.FullName, "details.json");
        const string previous = "previous evidence";
        try
        {
            await File.WriteAllTextAsync(report, previous);
            var script = Path.Combine(Ratchet.RepoRoot(), "tools", "commander-audit.ps1");
            var fixture = Path.Combine(folder.FullName, "fixture.json");
            var revision = new string('f', 40);
            string[] options = failure switch
            {
                "missing revision" => [],
                "short revision" => ["-ExpectedRevision", revision[..8]],
                "malformed revision" => ["-ExpectedRevision", new string('z', 40)],
                "unknown option" => ["-ExpectedRevision", revision, "-UnknownOption", "extra"],
                "duplicate option" => ["-ExpectedRevision", revision, "-Out", report],
                _ => ["-ExpectedRevision"],
            };
            var result = await RunProcess(folder.FullName, "pwsh",
                ["-NoProfile", "-NonInteractive", "-File", script, "-Fixture", fixture, "-Out", report, "-DetailsOut", details, .. options]);

            Assert.Equal(2, result.ExitCode);
            Assert.Empty(result.Output);
            Assert.Contains(failure.EndsWith("revision", StringComparison.Ordinal) ? "full 40-character Git commit SHA"
                : "Provide each option once with its value.", result.Error);
            Assert.Equal(previous, await File.ReadAllTextAsync(report));
            Assert.False(File.Exists(details));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task LauncherRefusesUntrackedSourceEvenWhenGitHidesUntrackedFiles()
    {
        var folder = Directory.CreateTempSubdirectory("majik-commander-audit-git-");
        try
        {
            var checkout = Directory.CreateDirectory(Path.Combine(folder.FullName, "audit checkout")).FullName;
            var tools = Directory.CreateDirectory(Path.Combine(checkout, "tools")).FullName;
            var script = Path.Combine(tools, "commander-audit.ps1");
            File.Copy(Path.Combine(Ratchet.RepoRoot(), "tools", "commander-audit.ps1"), script);
            async Task<string> Git(params string[] args)
            {
                var result = await RunProcess(checkout, "git", args);
                Assert.True(result.ExitCode == 0, result.Error);
                return result.Output.Trim();
            }

            await Git("init", "--quiet");
            await Git("config", "status.showUntrackedFiles", "no");
            await Git("add", "--", "tools/commander-audit.ps1");
            await Git("-c", "user.name=Audit Test", "-c", "user.email=audit@example.invalid", "-c", "commit.gpgsign=false",
                "commit", "--quiet", "--no-verify", "-m", "Test checkout");
            var revision = await Git("rev-parse", "HEAD");
            var console = Directory.CreateDirectory(Path.Combine(checkout, "Majik.Console")).FullName;
            await File.WriteAllTextAsync(Path.Combine(console, "Untracked.cs"), "// Untracked console source.");
            Assert.Empty(await Git("status", "--porcelain"));

            var fixture = Path.Combine(folder.FullName, "fixture.json");
            var report = Path.Combine(folder.FullName, "report.json");
            var details = Path.Combine(folder.FullName, "details.json");
            var result = await RunProcess(folder.FullName, "pwsh", "-NoProfile", "-NonInteractive", "-File", script,
                "-ExpectedRevision", revision, "-Fixture", fixture, "-Out", report, "-DetailsOut", details);

            Assert.Equal(2, result.ExitCode);
            Assert.Empty(result.Output);
            Assert.Contains("The audit requires a clean checkout.", result.Error);
            Assert.False(File.Exists(report));
            Assert.False(File.Exists(details));
        }
        finally
        {
            // Git writes loose objects as read-only files on Windows.
            if (OperatingSystem.IsWindows())
                foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories).Where(file => file.IsReadOnly))
                    file.IsReadOnly = false;
            folder.Delete(recursive: true);
        }
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunProcess(
        string directory, string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{executable} did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await output, await error);
    }
}

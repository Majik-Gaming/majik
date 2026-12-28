using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Majik.Bot.Probes;
using Majik.Console.Commands;
using Majik.Core.Rules;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class CommanderAuditCommandTests
{
    [Theory]
    [InlineData("run verdict")]
    [InlineData("deck verdict")]
    [InlineData("missing deck verdict")]
    public async Task AggregateReaderRejectsSerializedFlagsThatDisagreeWithAdmission(string mismatch)
    {
        var decks = Enumerable.Range(0, 4).SelectMany(index => new[] { 2, 4 }.Select(seats =>
            new CommanderAuditRow($"Deck {index}", seats, 100, 80, 0, 0, 0, []))).ToArray();
        var admission = new CommanderAuditReport("revision", "manifest", decks, []);
        var root = JsonSerializer.SerializeToNode(admission, CommanderAuditJson.Reports)!.AsObject();
        using (var valid = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(root)))
            Assert.True((await CommanderAuditJson.ReadAggregateAsync(valid)).AllReady);

        if (mismatch == "run verdict") root["allReady"] = false;
        else if (mismatch == "deck verdict") root["decks"]![0]!["admitted"] = false;
        else root["decks"]![0]!.AsObject().Remove("admitted");

        using var invalid = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(root));
        await Assert.ThrowsAsync<InvalidDataException>(() => CommanderAuditJson.ReadAggregateAsync(invalid));
    }

    [Theory]
    [InlineData("NotImplemented, NotImplemented")]
    [InlineData("notimplemented")]
    public async Task AggregateReaderRequiresOneDeclaredProblemKind(string kind)
    {
        var row = new CommanderAuditRow("Deck", 2, 100, 80, 1, 0, 1, [new(DeckProblemKind.NotImplemented, 1)]);
        var admission = new CommanderAuditReport("revision", "manifest", [row], []);
        var root = JsonSerializer.SerializeToNode(admission, CommanderAuditJson.Reports)!.AsObject();
        root["decks"]![0]!["problemCounts"]![0]!["kind"] = kind;

        using var input = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(root));
        await Assert.ThrowsAsync<JsonException>(() => CommanderAuditJson.ReadAggregateAsync(input));
    }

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
        var revision = BuildRevision() ?? new string('f', 40);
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
            var script = CopyLauncher(checkout);
            await Git(checkout, "init", "--quiet");
            await Git(checkout, "config", "status.showUntrackedFiles", "no");
            await Git(checkout, "add", "--", "tools/commander-audit.ps1");
            await Git(checkout, "-c", "user.name=Audit Test", "-c", "user.email=audit@example.invalid", "-c", "commit.gpgsign=false",
                "commit", "--quiet", "--no-verify", "-m", "Test checkout");
            var revision = await Git(checkout, "rev-parse", "HEAD");
            var console = Directory.CreateDirectory(Path.Combine(checkout, "Majik.Console")).FullName;
            await File.WriteAllTextAsync(Path.Combine(console, "Untracked.cs"), "// Untracked console source.");
            Assert.Empty(await Git(checkout, "status", "--porcelain"));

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
            DeleteCheckout(folder);
        }
    }

[Fact]
    public async Task LauncherBuildsWithoutIgnoredCompileInputs()
    {
        var folder = Directory.CreateTempSubdirectory("majik-commander-audit-snapshot-");
        try
        {
            var checkout = folder.CreateSubdirectory("audit checkout").FullName;
            var script = CopyLauncher(checkout);
            var console = Directory.CreateDirectory(Path.Combine(checkout, "Majik.Console")).FullName;
            var project = Path.Combine(console, "Majik.Console.csproj");
            await File.WriteAllTextAsync(Path.Combine(checkout, ".gitignore"), "logs/\n[Bb]in/\n[Oo]bj/\n");
            await File.WriteAllTextAsync(project, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <OutputType>Exe</OutputType>
                    <TargetFramework>net10.0</TargetFramework>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                  <Target Name="CheckCompileInputs" BeforeTargets="CoreCompile">
                    <Error Condition="'%(Compile.Filename)' == 'ReviewInput'" Text="The ignored review source reached the build." />
                  </Target>
                </Project>
                """);
            await File.WriteAllTextAsync(Path.Combine(console, "Program.cs"), """
                using System.Reflection;

                if (args is not ["commander-audit", "--fixture", var fixture, "--expect-revision", var revision,
                    "--out", var aggregate, "--details-out", var details]) return 2;
                var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
                if (!version.EndsWith("+" + revision, StringComparison.Ordinal)) return 2;
                File.WriteAllText(aggregate, revision);
                File.Copy(fixture, details);
                return 1;
                """);

            await Git(checkout, "init", "--quiet");
            await Git(checkout, "config", "status.showUntrackedFiles", "no");
            await Git(checkout, "add", ".");
            await Git(checkout, "-c", "user.name=Audit Test", "-c", "user.email=audit@example.invalid", "-c", "commit.gpgsign=false",
                "commit", "--quiet", "--no-verify", "-m", "Test audit snapshot");
            var revision = await Git(checkout, "rev-parse", "HEAD");
            var logs = Directory.CreateDirectory(Path.Combine(console, "logs")).FullName;
            var ignored = Path.Combine(logs, "ReviewInput.cs");
            await File.WriteAllTextAsync(ignored, "");
            Assert.Empty(await Git(checkout, "status", "--porcelain", "--untracked-files=all"));
            var compile = await RunProcess(checkout, "dotnet", "msbuild", project, "-getItem:Compile");
            Assert.Equal(0, compile.ExitCode);
            Assert.Contains("ReviewInput.cs", compile.Output);

            var fixture = Path.Combine(folder.FullName, "fixture.json");
            var aggregate = Path.Combine(folder.FullName, "aggregate.json");
            var details = Path.Combine(folder.FullName, "private.json");
            byte[] fixtureBytes = [31, 41, 59];
            await File.WriteAllBytesAsync(fixture, fixtureBytes);
            var result = await RunProcess(folder.FullName, "pwsh", "-NoProfile", "-NonInteractive", "-File", script,
                "-ExpectedRevision", revision, "-Fixture", fixture, "-Out", aggregate, "-DetailsOut", details);

            Assert.True(result.ExitCode == 1, result.Error + result.Output);
            Assert.Equal(revision, await File.ReadAllTextAsync(aggregate));
            Assert.Equal(fixtureBytes, await File.ReadAllBytesAsync(details));
            Assert.True(File.Exists(ignored));
            Assert.Empty(await Git(checkout, "status", "--short", "--untracked-files=all"));
            Assert.DoesNotContain("detached", await Git(checkout, "worktree", "list", "--porcelain"));
        }
        finally
        {
            DeleteCheckout(folder);
        }
    }

    [Fact]
    public async Task TheActualConsoleReturnsTwoForAnIncompatibleProbesAssembly()
    {
        var folder = Directory.CreateTempSubdirectory("majik-commander-audit-incompatible-");
        try
        {
            var bin = Directory.CreateDirectory(Path.Combine(folder.FullName, "bin", "Debug", "net10.0")).FullName;
            foreach (var dll in Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll"))
                File.Copy(dll, Path.Combine(bin, Path.GetFileName(dll)));
            foreach (var name in new[] { "Majik.Console.deps.json", "Majik.Console.runtimeconfig.json" })
                File.Copy(Path.Combine(AppContext.BaseDirectory, name), Path.Combine(bin, name));
            var project = Path.Combine(folder.FullName, "Majik.Console.csproj");
            await File.WriteAllTextAsync(project, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <OutputType>Exe</OutputType>
                    <UseAppHost>false</UseAppHost>
                  </PropertyGroup>
                </Project>
                """);
            var fixture = Path.Combine(folder.FullName, "fixture.json");
            var aggregate = Path.Combine(folder.FullName, "aggregate.json");
            var details = Path.Combine(folder.FullName, "private.json");
            byte[] previousAggregate = [1, 0, 255, 10];
            byte[] previousDetails = [254, 13, 0, 2];
            await File.WriteAllTextAsync(fixture, "{ malformed JSON");
            await File.WriteAllBytesAsync(aggregate, previousAggregate);
            await File.WriteAllBytesAsync(details, previousDetails);
            var revision = BuildRevision();
            string[] args = ["run", "--project", project, "--no-build", "--", "commander-audit", "--fixture", fixture,
                "--expect-revision", revision ?? new string('f', 40), "--out", aggregate, "--details-out", details];

            var control = await RunProcess(folder.FullName, "dotnet", args);
            Assert.Equal(2, control.ExitCode);
            Assert.Contains(revision is null ? "Build with -p:MajikStampCommit=true" : "The fixture must be a JSON array", control.Error);

            var oldProbes = CSharpCompilation.Create("Majik.Bot.Probes",
                [CSharpSyntaxTree.ParseText("namespace Majik.Bot.Probes; public static class CommanderAdmission { }")],
                [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var compiled = oldProbes.Emit(Path.Combine(bin, "Majik.Bot.Probes.dll"));
            Assert.True(compiled.Success, string.Join(Environment.NewLine, compiled.Diagnostics));
            var mixed = await RunProcess(folder.FullName, "dotnet", args);

            Assert.Equal(2, mixed.ExitCode);
            Assert.Contains("The Commander audit assemblies are incompatible.", mixed.Error);
            Assert.DoesNotContain("Unhandled exception", mixed.Error);
            Assert.Empty(mixed.Output);
            Assert.Equal(previousAggregate, await File.ReadAllBytesAsync(aggregate));
            Assert.Equal(previousDetails, await File.ReadAllBytesAsync(details));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedPublicationRestoresThePrivateReport(bool hasPreviousPrivateReport)
    {
        var folder = Directory.CreateTempSubdirectory("majik-commander-audit-publish-");
        try
        {
            var aggregate = Path.Combine(folder.FullName, "aggregate.json");
            var details = Path.Combine(folder.FullName, "private.json");
            byte[] previousAggregate = [0, 1, 255, 13, 10];
            byte[] previousDetails = [0, 2, 254, 10];
            Directory.CreateDirectory(aggregate); // Staging succeeds but file replacement fails on every platform.
            var sentinel = Path.Combine(aggregate, "previous-report");
            await File.WriteAllBytesAsync(sentinel, previousAggregate);
            if (hasPreviousPrivateReport) await File.WriteAllBytesAsync(details, previousDetails);

            var failed = await Record.ExceptionAsync(() =>
                CommanderAuditCommand.PublishReportsAsync(aggregate, [10], (details, new byte[] { 11 })));
            Assert.True(failed is IOException or UnauthorizedAccessException, failed?.ToString());
            Assert.Equal(previousAggregate, await File.ReadAllBytesAsync(sentinel));
            if (hasPreviousPrivateReport) Assert.Equal(previousDetails, await File.ReadAllBytesAsync(details));
            else Assert.False(File.Exists(details));

            if (OperatingSystem.IsWindows())
            {
                File.Delete(sentinel);
                Directory.Delete(aggregate);
                await File.WriteAllBytesAsync(aggregate, previousAggregate);
                using (File.Open(aggregate, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    failed = await Record.ExceptionAsync(() =>
                        CommanderAuditCommand.PublishReportsAsync(aggregate, [10], (details, new byte[] { 11 })));
                    Assert.True(failed is IOException or UnauthorizedAccessException, failed?.ToString());
                }
                Assert.Equal(previousAggregate, await File.ReadAllBytesAsync(aggregate));
                if (hasPreviousPrivateReport) Assert.Equal(previousDetails, await File.ReadAllBytesAsync(details));
                else Assert.False(File.Exists(details));
            }

            var expectedFiles = (OperatingSystem.IsWindows() ? 1 : 0) + (hasPreviousPrivateReport ? 1 : 0);
            Assert.Equal(expectedFiles, Directory.EnumerateFiles(folder.FullName).Count());
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SuccessfulPublicationReplacesBothReportsAcrossDirectories()
    {
        var folder = Directory.CreateTempSubdirectory("majik-commander-audit-publish-");
        try
        {
            var aggregate = Path.Combine(folder.CreateSubdirectory("public").FullName, "aggregate.json");
            var details = Path.Combine(folder.CreateSubdirectory("private").FullName, "details.json");
            await File.WriteAllBytesAsync(aggregate, [0]);
            await File.WriteAllBytesAsync(details, [0]);
            await CommanderAuditCommand.PublishReportsAsync(aggregate, [10], (details, new byte[] { 11 }));

            Assert.Equal(new byte[] { 10 }, await File.ReadAllBytesAsync(aggregate));
            Assert.Equal(new[] { details, aggregate },
                Directory.EnumerateFiles(folder.FullName, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
            Assert.Equal(new byte[] { 11 }, await File.ReadAllBytesAsync(details));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static string CopyLauncher(string checkout)
    {
        var tools = Directory.CreateDirectory(Path.Combine(checkout, "tools")).FullName;
        foreach (var name in new[] { "commander-audit.ps1", "commander-audit-snapshot.ps1" })
            File.Copy(Path.Combine(Ratchet.RepoRoot(), "tools", name), Path.Combine(tools, name));
        return Path.Combine(tools, "commander-audit.ps1");
    }

    private static string? BuildRevision()
    {
        var version = typeof(CommanderAuditCommand).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        var separator = version.IndexOf('+');
        // Only a local build may lack the revision: a hosted build that lost it would otherwise pass.
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") Assert.True(separator >= 0, version);
        return separator < 0 ? null : version[(separator + 1)..];
    }

    private static async Task<string> Git(string checkout, params string[] args)
    {
        var result = await RunProcess(checkout, "git", args);
        Assert.True(result.ExitCode == 0, result.Error);
        return result.Output.Trim();
    }

    private static void DeleteCheckout(DirectoryInfo folder)
    {
        // Git writes loose objects as read-only files on Windows.
        if (OperatingSystem.IsWindows())
            foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories).Where(file => file.IsReadOnly))
                file.IsReadOnly = false;
        folder.Delete(recursive: true);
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

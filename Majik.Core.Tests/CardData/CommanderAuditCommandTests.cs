using System.Reflection;
using Majik.Console.Commands;
using Xunit;

namespace Majik.Core.Tests.CardData;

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
}

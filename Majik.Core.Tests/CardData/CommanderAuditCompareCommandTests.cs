using Majik.Console.Commands;
using Xunit;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class CommanderAuditCompareCommandTests
{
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
}

using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #6414 — xUnit otherwise enumerates the data of every theory of this project at
/// discovery, before the filter applies: each filtered run paid 25 to 30 s for it.
/// The setting is <c>xunit.runner.json</c> beside the test assembly.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TheoriesAreEnumeratedAsTheyRunGuardTests
{
    [Fact]
    public void TheRunnerIsToldNotToPreEnumerateTheories()
    {
        var settings = Path.Combine(AppContext.BaseDirectory, "xunit.runner.json");
        File.Exists(settings).Should().BeTrue(
            "the runner reads the file beside the assembly; the project copies it there");

        using var json = JsonDocument.Parse(File.ReadAllText(settings));
        json.RootElement.TryGetProperty("preEnumerateTheories", out var value).Should().BeTrue();
        value.ValueKind.Should().Be(JsonValueKind.False);
    }
}

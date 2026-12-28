using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>A game has one source of cards: the catalog of its build. Only the setup of a test run may put
/// another in its place, so no shipped project names that method or the switch that asks for it.</summary>
[Trait("Category", "Guard")]
public sealed class ProcessCatalogGuardTests
{
    private const string Owner = "Majik.Core/CardData/NamedCardFactory.cs";

    [Fact]
    public void NoShippedProjectReplacesTheCatalog()
    {
        string[] shipped = ["Majik.Core", "Majik.Core.Api", "Majik.Bot", "Majik.Bot.Probes", "Majik.Console", "Majik.Server",
            "Majik.DefinitionPack", "Majik.DefinitionPack.Tool"];
        var sources = Ratchet.Working.Sources(shipped, ".cs").ToArray();
        Assert.Contains(sources, file => file.Path == Owner && file.Text.Contains("void UseTestCatalog(", StringComparison.Ordinal));
        Assert.Empty(sources.Where(file => file.Path != Owner && file.Text.Contains("UseTestCatalog", StringComparison.Ordinal)
                || file.Text.Contains("MAJIK_TEST_PACKED_DEFINITIONS", StringComparison.Ordinal))
            .Select(file => file.Path));
    }
}

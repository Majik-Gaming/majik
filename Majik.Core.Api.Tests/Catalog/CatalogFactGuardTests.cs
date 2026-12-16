using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Catalog;

[Trait("Category", "Guard")]
public sealed class CatalogFactGuardTests
{
    [Fact]
    public void TheCatalog_IsCurrent()
    {
        var catalog = AbilityCatalog.Build();
        var facts = CatalogFacts.Expected(catalog);
        var folder = Path.Combine(AbilityCatalog.Folder(), "Facts");
        if (Environment.GetEnvironmentVariable("MAJIK_UPDATE_CATALOG") == "1")
        {
            CatalogFacts.Write(folder, facts);
            CatalogPins.Write(AbilityCatalog.Folder(), catalog);
            return;
        }

        CatalogFacts.Differences(folder, facts).Should().BeEmpty(
            $"the tracked catalog facts must match the current build; {GeneratedTables.HowToRegenerate("catalog")}");
        if (Environment.GetEnvironmentVariable("MAJIK_CATALOG_EVIDENCE") is { Length: > 0 } evidence)
        {
            Directory.CreateDirectory(evidence);
            File.WriteAllText(Path.Combine(evidence, "summary.tsv"), AbilityCatalog.FormatSummary(catalog));
            File.WriteAllText(Path.Combine(evidence, "next.tsv"), AbilityCatalog.FormatNext(catalog));
            File.WriteAllText(Path.Combine(evidence, "families.tsv"), AbilityCatalog.FormatFamilies(catalog));
        }
    }
}

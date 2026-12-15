using Xunit;

namespace Majik.Core.Api.Tests.Catalog;

[Trait("NotAGuard", "Opt-in catalog report invoked by tools/catalog.sh")]
public sealed class CatalogReportExport
{
    [Fact]
    public void WriteWhenRequested()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_CATALOG_OUT") is not { Length: > 0 } folder)
            return;

        var result = AbilityCatalog.Build();
        Directory.CreateDirectory(folder);
        foreach (var (name, text) in new (string Name, string Text)[]
        {
            ("rows.tsv", AbilityCatalog.FormatRows(result)),
            ("families.tsv", AbilityCatalog.FormatFamilies(result)),
            ("nodes.tsv", AbilityCatalog.FormatNodes(result)),
            ("next.tsv", AbilityCatalog.FormatNext(result)),
            ("pairs.tsv", AbilityCatalog.FormatPairs(result)),
            ("summary.tsv", AbilityCatalog.FormatSummary(result)),
            (AbilityCatalog.OwnersFile, result.Owners.Format()),
        })
            File.WriteAllText(Path.Combine(folder, name), text);
    }
}

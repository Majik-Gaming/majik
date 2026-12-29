using Majik.Core.Api.Tests.GeneratedDefinitions;
using Majik.Core.CardData;
using Majik.Core.CardText;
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
        var playable = EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue)
            .Where(card => !card.IsAnotherPrinting).ToArray();
        var reusable = playable.Count(card => DefinitionGenerator.Generate(new RenamedCard(card).Row).Card is not null);
        result = result with { Summary = [.. result.Summary, ("playable cards whose text generates a new card", reusable, playable.Length)] };
        Directory.CreateDirectory(folder);
        foreach (var (name, text) in new (string Name, string Text)[]
        {
            ("rows.tsv", AbilityCatalog.FormatRows(result)),
            ("families.tsv", AbilityCatalog.FormatFamilies(result)),
            ("nodes.tsv", AbilityCatalog.FormatNodes(result)),
            ("next.tsv", AbilityCatalog.FormatNext(result)),
            ("pairs.tsv", AbilityCatalog.FormatPairs(result)),
            ("parts.tsv", CatalogWorkReports.Parts(result)),
            ("needs.tsv", CatalogWorkReports.Needs(result.Refused)),
            ("summary.tsv", AbilityCatalog.FormatSummary(result)),
            (AbilityCatalog.OwnersFile, result.Owners.Format()),
        })
            File.WriteAllText(Path.Combine(folder, name), text);
    }
}

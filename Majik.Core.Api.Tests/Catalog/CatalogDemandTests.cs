using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Catalog;

[Trait("Category", "Guard")]
public sealed class CatalogDemandTests
{
    [Fact]
    public void DemandInputUsesRankOrderAndRejectsDuplicateCards()
    {
        using var input = new StringReader("rank\tname\ttype\n20\tFirst\n2\tSecond\tArtifact\n");
        Assert.Equal([2, 20], CatalogDemand.ReadDemand(input).Select(d => d.Rank));
        using var duplicate = new StringReader("1\tFirst\n2\tfirst\n");
        Assert.Throws<InvalidDataException>(() => CatalogDemand.ReadDemand(duplicate));
    }

    [Fact]
    public void WorkCreditsPrintedCoverageAndKeepsKnownHoldsOpen()
    {
        var node = new AbilityCatalog.NodeRow("c", "keyword", "Flying", "candidate:c", "", 3, 0, 0, "", "");
        var ranked = new HashSet<string> { "family:a", "row:b", "node:c" };
        var work = new CatalogDemand.CardWork(
            [new(1, ["family:a"], [node]), new(2, ["row:b"], [node])], [], true);

        Assert.Equal([("family:a", false, 0.5), ("row:b", false, 0.5), ("node:c", true, 1.0)], work.Credit(ranked));
        Assert.False(work.NeedsOneOff(ranked));

        var gated = work with { Gates = ["#42"] };
        Assert.All(gated.Credit(ranked), c => Assert.False(c.Completes));
        Assert.False(gated.NeedsOneOff(ranked));
        Assert.True((gated with { Gates = ["one-off: verify card"] }).NeedsOneOff(ranked));

        var opaque = node with { Kind = "effect" };
        var mixed = work with { Lines = [work.Lines[0], new(2, ["one-off:b"], [opaque])] };
        Assert.Contains(("node:c", false, 0.5), mixed.Credit(ranked));
        Assert.True(mixed.NeedsOneOff(ranked));
    }

    [Fact]
    public void DemandCompletionStillRequiresTheCardDefinition()
    {
        const string earlierCard = "Diminish";
        var pool = EmbeddedCardRepository.Shared;
        // Any spell of one line that still waits for its definition and shares the line with another card.
        var shared = pool.Search(null, implementedOnly: false, int.MaxValue)
            .Where(card => !card.IsAnotherPrinting && card.TypeLine is "Instant" or "Sorcery"
                && card.OracleText is { Length: > 0 } text && !text.Contains('\n', StringComparison.Ordinal))
            .GroupBy(card => card.OracleText, StringComparer.Ordinal)
            .First(line => line.Count() > 1 && line.Any(card => NewCards.AwaitsDefinition(card.Name)));
        var awaiting = shared.First(card => NewCards.AwaitsDefinition(card.Name));
        var currentPoolCard = awaiting.Name;
        string[] sample = [currentPoolCard, earlierCard, shared.First(card => card != awaiting).Name];
        var catalog = AbilityCatalog.Build([.. sample.Select(name => pool.GetByName(name)!)], new AbilityCatalog.Owners());
        Assert.True(NewCards.AwaitsDefinition(currentPoolCard));
        Assert.False(NewCards.AwaitsDefinition(earlierCard));

        var report = CatalogDemand.Report([new(1, currentPoolCard, awaiting.TypeLine!)], [], catalog, all: true);
        var ordering = report.Split("## Demand-weighted completions and today's catalog order", StringSplitOptions.None)[1]
            .Split("## Blockers for unplayable cards", StringSplitOptions.None)[0];
        var normalised = Assert.Single(catalog.Index.Lines[currentPoolCard]).Row;
        var wording = $"row:{RowNormaliser.RowId(normalised)} · ";
        // The side-by-side Current unit column can show the same unit at a different rank.
        var rows = ordering.Split('\n').Select(line => line.Split('|', StringSplitOptions.TrimEntries));
        var row = Assert.Single(rows,
            cells => cells.Length > 5 && cells[2].StartsWith(wording, StringComparison.Ordinal));
        Assert.Equal("0 / 0.500", row[5]);
        var blockers = Assert.Single(report.Split('\n'), line => line.Contains($"| {currentPoolCard} |", StringComparison.Ordinal));
        Assert.Contains("one-off: add card definition", blockers);
    }
}

[Trait("NotAGuard", "Opt-in catalog report invoked by tools/catalog.sh")]
public sealed class CatalogDemandReport
{
    [Fact]
    public void WriteWhenRequested()
    {
        var path = Environment.GetEnvironmentVariable(CatalogDemand.InputVariable);
        var output = Environment.GetEnvironmentVariable(CatalogDemand.OutputVariable);
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(output)) return;
        var deckPath = Environment.GetEnvironmentVariable(CatalogDemand.DecksVariable);
        using var input = File.OpenText(path);
        var demand = CatalogDemand.ReadDemand(input);
        var decks = string.IsNullOrWhiteSpace(deckPath) ? [] : CatalogDemand.ReadDecks(deckPath);
        var all = Environment.GetEnvironmentVariable(CatalogDemand.AllVariable) == "1";
        File.WriteAllText(output, CatalogDemand.Report(demand, decks, AbilityCatalog.Build(), all));
    }
}

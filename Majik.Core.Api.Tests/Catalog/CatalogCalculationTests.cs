using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>
/// #5973 — the reports are calculated on read, so no tracked table shows that the calculation itself changed. These tests do:
/// what the catalog reads from the printed pool is pinned, and the figures that follow from the records, the readers and the
/// proofs are worked out a second time from where each row and node is printed. Nothing here changes when a card is proved.
/// </summary>
[Trait("Category", "Guard")]
public sealed class CatalogCalculationTests
{
    // Changed only by a refresh of the pool or a change to how a printed line is cut (PrintedLines, RowNormaliser, NodeSplitter,
    // AbilityCatalog.KindOf, the keyword list of OracleLines). When it is meant, copy the actual values of the failure here and
    // say in the pull request what changed: compare the reports of tools/catalog.sh on both revisions.
    private const string RowsOfThePool = "e9c4a63b40e1106e73a9f80296918be6ba905156fe0973c933457fd88ef8dcbc";
    private const string NodesOfThePool = "50c5238281efa49aec6b60a990bc8612b8ca091ba74be43c124cf114f5d7a757";
    private const string CoverageOfThePool =
        "9261/32699 19603/32699 7055/32699 17128/32699 5381/32699 14620/32699 3694/32699 11530/32699 "
        + "7330/26787 4745/26787 3036/26787 1682/26787 19457/26787 12725/32699";

    private static readonly Lazy<AbilityCatalog.Result> Built = new(AbilityCatalog.Build);

    private static AbilityCatalog.Result Catalog => Built.Value;

    [Fact]
    public void WhatTheCatalogReadsFromThePrintedPool_IsPinned()
    {
        using var all = new FluentAssertions.Execution.AssertionScope();
        Digest(Catalog.Rows.Select(r => Inv($"{r.Id}\t{r.Text}\t{r.Kind}\t{r.Cards}\t{r.Lines}\t{r.Examples}")))
            .Should().Be(RowsOfThePool, "the rows cut from the printed pool are the same until the pool or the cut changes on purpose");
        Digest(Catalog.Nodes.Select(n => Inv($"{n.Id}\t{n.Kind}\t{n.Reading}\t{n.Family}\t{n.Cards}\t{n.Completes}\t{n.Examples}")))
            .Should().Be(NodesOfThePool, "the node readings cut from the printed pool are the same until the pool or the cut changes on purpose");
        string.Join(' ', Catalog.Summary.Where(m => m.Metric.Contains("node reading", StringComparison.Ordinal)
                || m.Metric.StartsWith("cards wholly covered", StringComparison.Ordinal)).Select(m => Inv($"{m.Done}/{m.Total}")))
            .Should().Be(CoverageOfThePool, "the coverage measures count the printed pool only");
    }

    [Fact]
    public void RowsAndNodes_SayWhatTheRecordsOfTheirCardsSay()
    {
        var records = CardRecords.All;
        var valid = AbilityCatalog.Pool().Where(c => records.TryGetValue(c.Name, out var r) && r.TextHash == CardRecords.TextHash(c))
            .ToDictionary(c => c.Name, c => records[c.Name], StringComparer.Ordinal);
        bool Proved(AbilityCatalog.Occurrence at) =>
            valid.TryGetValue(at.Card, out var record) && record.Lines.Any(l => l.Line == at.Line && l.IsProved);
        static int Cards(IEnumerable<AbilityCatalog.Occurrence> at) => at.Select(o => o.Card).Distinct(StringComparer.Ordinal).Count();

        var wrong = new List<string>();
        foreach (var row in Catalog.Rows)
        {
            var at = Catalog.Index.Rows[row.Text];
            if (row.RecordCards != Cards(at.Where(o => records.ContainsKey(o.Card))) || row.ProvedCards != Cards(at.Where(Proved)))
                wrong.Add($"row {row.Id}: cards with a record or a proof");
            var untouched = row.Status is AbilityCatalog.Implemented or AbilityCatalog.NotStarted;
            if (untouched && (row.ProvedCards > 0 || row.Status != Untouched(row.RecordCards))) wrong.Add($"row {row.Id}: {row.Status}");
            if (row.Done && row.ProvedCards == 0) wrong.Add($"row {row.Id}: {row.Status} with no proved card");
        }
        foreach (var node in Catalog.Nodes)
        {
            if (node.RecordCards != Cards(Catalog.Index.Nodes[(node.Kind, node.Reading)].Where(o => records.ContainsKey(o.Card))))
                wrong.Add($"node {node.Id}: cards with a record");
            if (node.Status is AbilityCatalog.Implemented or AbilityCatalog.NotStarted && node.Status != Untouched(node.RecordCards))
                wrong.Add($"node {node.Id}: {node.Status}");
        }
        wrong.Should().BeEmpty();

        static string Untouched(int recordCards) => recordCards > 0 ? AbilityCatalog.Implemented : AbilityCatalog.NotStarted;
    }

    [Fact]
    public void TheSummary_AddsUp()
    {
        var pool = AbilityCatalog.Pool();
        var done = Catalog.Rows.Where(r => r.Done).Select(r => r.Text).ToHashSet(StringComparer.Ordinal);
        var lines = Catalog.Index.Lines.SelectMany(c => c.Value.GroupBy(l => l.Line)).ToList();
        var read = FamilyRegistry.LineFamilies.SelectMany(f => f.All()).Select(f => (f.Card, f.Line)).ToHashSet();
        static CardRecord? Record(CardEntity card) =>
            CardRecords.All.TryGetValue(card.Name, out var record) && record.TextHash == CardRecords.TextHash(card) ? record : null;
        bool Read(CardEntity card, int line) => read.Contains((card.Name, line)) || Record(card)?.Lines.Any(
            l => l.Line == line && l.IsProved && l.ProvedBy.Any(p => Regex.IsMatch(p, @"^family:[a-z0-9-]+\("))) == true;

        var expected = new Dictionary<string, (int Done, int Total)>(StringComparer.Ordinal)
        {
            ["rows"] = (done.Count, Catalog.Rows.Count),
            // A current record that proves every printed line of the card, its characteristics (line 0) included.
            [AbilityCatalog.CardsPlayable] = (pool.Count(c => Record(c) is { } record
                && PrintedLines.Of(c).All(l => record.Lines.Any(p => p.Line == l.Number && p.IsProved))), pool.Count),
            ["lines"] = (lines.Count(l => l.All(r => done.Contains(r.Row))), lines.Count),
            ["rows on 2 or more cards"] = (Catalog.Rows.Count(r => r.Done && r.Cards >= 2), Catalog.Rows.Count(r => r.Cards >= 2)),
            ["cards playable if checked"] = (Catalog.Index.Lines.Count(c => c.Value.All(l => done.Contains(l.Row))), pool.Count),
            ["cards wholly read"] = (pool.Count(c => PrintedLines.Of(c).Where(l => l.Number > 0).All(l => Read(c, l.Number))), pool.Count),
            ["rows on per-card games"] = (Catalog.Rows.Count(r => r.Status == AbilityCatalog.PerCardGames), Catalog.Rows.Count),
        };
        foreach (var kind in Catalog.Rows.GroupBy(r => r.Kind)) expected["rows: " + kind.Key] = (kind.Count(r => r.Done), kind.Count());
        var families = Catalog.Rows.Where(r => Real(r.Family)).GroupBy(r => r.Family).ToList();
        expected[AbilityCatalog.FamiliesMetric] = (families.Count(f => f.All(r => r.Done)), families.Count);

        var summary = Catalog.Summary.ToDictionary(m => m.Metric, m => (m.Done, m.Total), StringComparer.Ordinal);
        foreach (var (metric, figure) in expected) summary.Should().Contain(metric, figure);
    }

    [Fact]
    public void TheWorkList_FollowsFromTheRowsAndTheRefusedCards()
    {
        var open = Catalog.Rows.Where(r => !r.Done).ToDictionary(r => r.Text, StringComparer.Ordinal);
        var rowsOf = Catalog.Index.Lines.ToDictionary(c => c.Key,
            c => c.Value.Select(l => l.Row).Distinct(StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        var nodesOf = Catalog.Index.Nodes.SelectMany(n => n.Value.Select(o => (o.Card, n.Key))).Distinct().ToLookup(n => n.Card, StringComparer.Ordinal);

        var members = open.Values.Where(r => r.Family != AbilityCatalog.Unique)
            .ToLookup(r => Real(r.Family) ? "family:" + r.Family : "row:" + r.Id, StringComparer.Ordinal);
        Catalog.Next.Where(u => !u.Id.StartsWith("node:", StringComparison.Ordinal) && u.Id != CatalogUnlocks.Definition)
            .Select(u => u.Id).Should().BeEquivalentTo(members.Select(m => m.Key), "every row to do that has a unit is on the list");

        var nodes = Catalog.Nodes.ToDictionary(n => "node:" + n.Id, StringComparer.Ordinal);
        var refused = Catalog.Refused;
        var unlocked = refused.Where(c => !c.Held).SelectMany(c => (c.Blockers.Count == 1 ? c.Blockers : [])
            .Concat(!c.NeedsDefinition && c.Nodes.Count == 1 ? c.Nodes : [])).CountBy(u => u).ToDictionary(StringComparer.Ordinal);
        var wrong = new List<string>();
        foreach (var unit in Catalog.Next)
        {
            if (unit.Unlocks != unlocked.GetValueOrDefault(unit.Id)) wrong.Add($"{unit.Id}: unlocks");
            if (unit.Id == CatalogUnlocks.Definition) continue;
            var node = nodes.GetValueOrDefault(unit.Id);
            var texts = members[unit.Id].Select(r => r.Text).ToHashSet(StringComparer.Ordinal);
            var cards = (node is null ? texts.SelectMany(t => Catalog.Index.Rows[t]) : Catalog.Index.Nodes[(node.Kind, node.Reading)])
                .Select(o => o.Card).Distinct(StringComparer.Ordinal).ToList();
            var parts = cards.ConvertAll(c => node is null
                ? (double)rowsOf[c].Count(texts.Contains) / rowsOf[c].Count(open.ContainsKey) : 1.0 / nodesOf[c].Count());
            if (unit.Cards != cards.Count || unit.Completes != parts.Count(p => p == 1) || Math.Abs(unit.Share - parts.Sum()) > 0.001)
                wrong.Add($"{unit.Id}: cards, completes or share");
        }
        wrong.Should().BeEmpty();

        // Each card the gate refuses is asked once what it needs (a reversible printing is counted as the card it prints twice).
        var gate = FamilyCards.Gate();
        var pool = AbilityCatalog.Pool();
        refused.Select(c => c.Name).Should().BeEquivalentTo(pool
            .Where(c => gate.ContainsKey(c.Name) && CharacteristicsInAGameTests.CardItPrints(c) is null).Select(c => c.Name));
        var hashes = pool.ToDictionary(c => c.Name, CardRecords.TextHash, StringComparer.Ordinal);
        bool LineZero(string card) => CardRecords.All.TryGetValue(card, out var record) && record.TextHash == hashes[card]
            && record.Lines.Any(l => l.Line == 0 && l.IsProved);
        refused.Where(c => !c.Held && !c.NeedsDefinition && !LineZero(c.Name) && !PrintedStructure.IsProved(c.Name))
            .Should().BeEmpty("a card whose characteristics do not hold is unlocked by no unit");
    }

    private static bool Real(string family) =>
        family != AbilityCatalog.Unique && !family.StartsWith("candidate:", StringComparison.Ordinal);

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string Digest(IEnumerable<string> lines) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
}

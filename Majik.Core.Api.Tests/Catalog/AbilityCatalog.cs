using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>
/// #5343 (step L1 of the line-shape proof design, section 9) — the ability
/// catalog: one row for each distinct ability as printed anywhere in the pool,
/// with what is done of it. Generated from the pool, the done records and the
/// family readers, with ownership from their local declarations.
/// <para>
/// A row is a printed line (the split the done records use,
/// <see cref="PrintedLines.Of(CardEntity)"/>, line 0 left out; a modal paragraph is one line with its modes as parts) with only the
/// card's own name, numbers and mana costs normalised (<see cref="RowNormaliser.Normalise"/>).
/// Every other difference is a row of its own. A family sits one level above
/// rows; a row maps to at most one.
/// </para>
/// </summary>
public static class AbilityCatalog
{
    public const string OwnersFile = "catalog-owners.tsv";

    public const string NotStarted = "not started";
    public const string Implemented = "implemented";
    public const string ReaderExists = "reader exists";
    public const string PerCardGames = "per-card games";
    public const string FamilyProved = "family proved";
    public const string ProvedOwnTest = "proved (own test)";

    public const string CardsPlayable = "cards playable";
    /// <summary>The cards still to do that hold a node reading no other card holds: the status page's estimate takes them as the slow part.</summary>
    public const string OpenOneOffCards = "cards not yet playable with a reading of one card only";
    public const string FamiliesMetric = "families proved / cited (not progress)";

    public const string Unique = "unique";
    public const string Unowned = "unowned";

    public static string Folder([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "Majik.Core", "CardData", "Catalog"));

    public const string RowsHeader =
        "row id\trow\tfamily\tkind\trules\tcards\tlines\trecord cards\tproved cards\texamples\tstatus\towner\tdepends on";
    public const string FamiliesHeader =
        "family\trows\trows done\tcards\tlines\tstatus\towner\tkind\treadings\tcells\texclusions\tper-card form\tblocks\trules\tpartitions\treader\tgames";
    public const string NextHeader = "rank\tunit\tkind\tunlocks\tcompletes\tshare\tcards\tlines\towner\tunit text\tpart rank";
    public const string PairsHeader = "rank\tfirst\tsecond\tunlocks\tfirst text\tsecond text";

    /// <summary>A pair is listed in <c>pairs.tsv</c> when the two units together unlock at least this many cards.</summary>
    public const int PairsFrom = 3;
    public const string SummaryHeader = "metric\tdone\ttotal";
    public const string NodesHeader = "node id\tkind\treading\tfamily\tsource\tcards\trecord cards\tcompletes\texamples\tstatus";

    /// <summary>The source of every node reading until the grammar reads a phrase (section 9.1).</summary>
    public const string CrudeSplit = "crude split";

    public sealed record Row(string Id, string Text, string Family, string Kind, int Cards, int Lines,
        int RecordCards, int ProvedCards, string Examples, string Status, string Owner)
    {
        public bool Done => Status is FamilyProved or ProvedOwnTest;
    }

    /// <summary>One family (section 9.1). <c>Readings</c> is the distinct readings its proof plays (-1: it has no proof yet);
    /// <c>CellsPassing</c> out of <c>CellsRequired</c> are the scenario cells with a real game (6.2), <c>Exclusions</c> the
    /// scenarios left out by a rule; <c>PerCardForm</c> says how its cards are proved; <c>Blocks</c> what keeps it from "family proved".</summary>
    public sealed record FamilyRow(string Id, int Rows, int RowsDone, int Cards, int Lines, string Status, string Owner,
        string Kind, int Readings, int CellsPassing, int CellsRequired, int Exclusions, string PerCardForm, string Blocks);

    /// <summary>One unit of work that is not done (section 9.1, L8): a family, a candidate row, a candidate node reading, or
    /// the card definitions new cards need. <c>Unlocks</c> is the number of cards refused today that would be playable if the
    /// unit alone were done (#5889, <see cref="CatalogUnlocks"/>);
    /// <c>Completes</c> the number of pool cards that become wholly done when the unit is, given what is done now (playable or not);
    /// <c>Share</c> the sum, over the cards it touches, of the part of the work left on a card that the unit does (a card with four rows left, one of them
    /// the unit's, gives 0.25), which orders units that complete none.</summary>
    public sealed record Unit(string Id, string Kind, string Text, int Cards, int Lines, int Completes, double Share, string Owner)
    {
        public int Unlocks { get; init; }
        public int? PartRank { get; init; }

        internal bool IsRefusalGroup => Id.StartsWith("refusal:", StringComparison.Ordinal);
    }

    /// <summary>Two units that only together unlock cards.</summary>
    public sealed record Pair(string First, string Second, int Unlocks);

    /// <summary>Where a row or a node reading is printed: the card, the line number, the printed paragraph and the line's section.</summary>
    public sealed record Occurrence(string Card, int Line, string Printed, LineSection Section);

    /// <summary>What <c>tools/catalog.sh --inventory</c> reads (section 10.2): where each row and each node reading is printed,
    /// and every printed line of every card with a row.</summary>
    public sealed record Index(
        IReadOnlyDictionary<string, List<Occurrence>> Rows,
        IReadOnlyDictionary<(string Kind, string Reading), List<Occurrence>> Nodes,
        IReadOnlyDictionary<string, List<(int Line, string Row, LineSection Section)>> Lines);

    /// <summary>One node reading (section 9.1, L3). <c>Completes</c> is the number of cards wholly covered by nodes on
    /// <see cref="CompletesAt"/> or more cards that hold this reading: what proving the reading is worth to them.</summary>
    public sealed record NodeRow(string Id, string Kind, string Reading, string Family, string Source, int Cards,
        int RecordCards, int Completes, string Examples, string Status);

    public sealed record Result(IReadOnlyList<Row> Rows, IReadOnlyList<FamilyRow> Families,
        IReadOnlyList<(string Metric, int Done, int Total)> Summary, IReadOnlyList<NodeRow> Nodes, IReadOnlyList<Unit> Next,
        IReadOnlyList<Pair> Pairs, Index Index, Owners Owners)
    {
        /// <summary>What each refused card still needs, from which <see cref="Unit.Unlocks"/> is counted.</summary>
        internal IReadOnlyList<CatalogUnlocks.Card> Refused { get; init; } = [];
        internal IReadOnlyList<CatalogPartPlan.Part> Parts { get; init; } = [];
    }

    /// <summary>The card count a unit needs to be shared, for the <c>completes</c> column of nodes.tsv.</summary>
    public const int CompletesAt = 3;

    /// <summary>Cards wholly covered by units on at least these many cards (2.3, 2.4).</summary>
    public static readonly int[] Thresholds = [2, 3, 5, 10];

    private const int RequiredScenarios = 6;

    // ---- the data -----------------------------------------------------------

    private sealed class Acc(string text)
    {
        public string Text = text;
        public readonly HashSet<string> Cards = new(StringComparer.Ordinal);
        public readonly HashSet<string> RecordCards = new(StringComparer.Ordinal);
        public readonly HashSet<string> ProvedCards = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> Kinds = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> Cited = new(StringComparer.Ordinal);
        public readonly HashSet<string> Readers = new(StringComparer.Ordinal);
        public int Lines;
        public bool OwnTest, Family;
    }

    private static readonly Regex Citation = new(@"^family:(?<name>[a-z0-9-]+)\(", RegexOptions.Compiled);

    public static IReadOnlyList<CardEntity> Pool() =>
        EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);

    /// <summary>A node reading and where it is printed (L8: whether a family reads it, whether a card's own test proves it).</summary>
    private sealed class NodeAcc
    {
        public readonly HashSet<string> Cards = new(StringComparer.Ordinal);
        public readonly HashSet<string> RecordCards = new(StringComparer.Ordinal);
        public readonly HashSet<(string Card, int Line)> Lines = [];
        public readonly HashSet<(string Card, int Line)> ReadLines = [];
        public readonly HashSet<(string Card, int Line)> OwnProvedLines = [];
        public readonly List<Occurrence> Occurrences = [];
        public readonly HashSet<string> KeywordRows = new(StringComparer.Ordinal);
        public readonly HashSet<string> ReadingFamilies = new(StringComparer.Ordinal);

        public bool ReadWhole => ReadLines.Count == Lines.Count;
    }

    /// <summary>What the family registry says of one family (section 9.2): whether it has every scenario cell and every reading.</summary>
    internal sealed record Standing(AuditedFamily? Family, int Readings, int Passing, int Required, int Exclusions, string Blocks)
    {
        public bool Proved => Family is { Info.Form: ProofForm.Scenarios } && Blocks.Length == 0;
        public string PerCardForm => Proved ? "definition-built" : "per-card games";
    }

    /// <summary>The real-game claims for required scenarios in a family's declared partitions.</summary>
    internal static IEnumerable<ProofCell> PassingProofs(AuditedFamily family, IEnumerable<ProofCell> cells, Func<string, bool> isRealGame)
    {
        var partitions = family.Info.PartitionsOrDefault;
        return cells.Where(c => c.Family == family.Id && partitions.Contains(c.Partition))
            .Where(c => !family.Info.Exclusions.Any(e => e.Scenario == c.Scenario && (e.Partition is null || e.Partition == c.Partition)))
            .Where(c => isRealGame(c.Test));
    }

    /// <summary>Count each scenario and partition once, even when more than one game proves the cell.</summary>
    internal static int PassingCells(AuditedFamily family, IEnumerable<ProofCell> cells, Func<string, bool> isRealGame) =>
        PassingProofs(family, cells, isRealGame).Select(c => (c.Scenario, c.Partition)).Distinct().Count();

    internal static Dictionary<string, Standing> Standings(IEnumerable<string> names,
        IReadOnlyList<AuditedFamily> audited, IReadOnlyList<ProofCell> cells, Func<string, (bool Real, string Why)> isRealGame)
    {
        var failures = FamilyAudit.Cells(audited, cells, isRealGame)
            .Concat(audited.SelectMany(FamilyAudit.Planned)).ToLookup(f => f.Family, StringComparer.Ordinal);
        var real = new Dictionary<string, bool>(StringComparer.Ordinal);
        var standings = new Dictionary<string, Standing>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var family = audited.FirstOrDefault(f => f.Id == name) ?? audited.FirstOrDefault(f => f.Id == "line." + name);
            if (family is null)
            {
                standings[name] = new Standing(null, -1, 0, RequiredScenarios, 0, "not registered: no family object, so no six-scenario proof");
                continue;
            }
            var partitions = family.Info.PartitionsOrDefault;
            var excluded = partitions.Sum(p => family.Info.Exclusions.Count(e => e.Partition is null || e.Partition == p));
            var required = partitions.Count * RequiredScenarios - excluded;
            var passing = PassingCells(family, cells, test => real.TryGetValue(test, out var ok) ? ok : real[test] = isRealGame(test).Real);
            var blocks = family.Info.Form == ProofForm.PerCardGames
                ? passing >= required
                    ? "proved per card: the readings and mutations are not audited yet (L16)"
                    : "the six scenarios are not written (per-card games only, L16)"
                : string.Join("; ", failures[family.Id].Select(f => f.Kind.ToString()).Distinct().OrderBy(k => k, StringComparer.Ordinal));
            var readings = family.HasMatchingProof ? family.Proof!.PoolReadings.Count : -1;
            standings[name] = new Standing(family, readings, passing, required, family.Info.Exclusions.Count, blocks);
        }
        return standings;
    }

    public static Result Build() => Build(Pool(), CatalogOwnerAttribute.Current);

    internal static Result Build(IReadOnlyList<CardEntity> pool, Owners owners)
    {
        var records = CardRecords.All;

        // The lines a family reader takes, by (card, line): readers that exist today.
        var readBy = new Dictionary<(string, int), string>();
        foreach (var family in FamilyRegistry.LineFamilies)
            foreach (var found in family.All()) readBy.TryAdd((found.Card, found.Line), family.Name);

        var rows = new Dictionary<string, Acc>(StringComparer.Ordinal);
        var cardsDone = 0;
        var cardsRead = 0;
        var openCards = new List<string>(); // the names of the cards that are not playable
        var lineRows = new List<List<string>>(); // the row texts of each printed line
        var cardRows = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal); // row texts of each card with rules text
        var nodeSplits = new Dictionary<(string Text, string Kind), IReadOnlyList<(string Kind, string Reading)>>();
        var cardNodes = new Dictionary<string, HashSet<(string Kind, string Reading)>>(StringComparer.Ordinal);
        var nodeAcc = new Dictionary<(string Kind, string Reading), NodeAcc>();
        var rowOccurrences = new Dictionary<string, List<Occurrence>>(StringComparer.Ordinal);
        var cardLines = new Dictionary<string, List<(int Line, string Row, LineSection Section)>>(StringComparer.Ordinal);
        var gate = FamilyCards.Gate();
        var refused = new List<RefusedLines>();
        foreach (var card in pool)
        {
            var record = records.GetValueOrDefault(card.Name);
            var valid = record is not null && string.Equals(record.TextHash, CardRecords.TextHash(card), StringComparison.Ordinal);
            if (!card.IsAnotherPrinting)
            {
                if (CardRecords.Judge(card, record) is null) cardsDone++;
                else openCards.Add(card.Name);
            }
            var names = new[] { card.Name }.Concat(card.Name.Split(" // ")).Concat(card.Faces.Select(f => f.Name)).ToList();
            var spell = IsSpell(card.TypeLine);
            var wholly = true;
            // #5889: a reversible printing is the card it prints twice, counted once there.
            var open = gate.ContainsKey(card.Name) && CharacteristicsInAGameTests.CardItPrints(card) is null
                ? new RefusedLines(card, valid ? record : null, []) : null;
            if (open is not null) refused.Add(open);
            foreach (var printed in PrintedLines.Of(card))
            {
                var number = printed.Number;
                if (number == 0) continue;
                var lineKinds = new Dictionary<string, string>(StringComparer.Ordinal);
                var plain = new Dictionary<string, string>(StringComparer.Ordinal); // the row without its section, for the node split
                var section = new Dictionary<string, LineSection>(StringComparer.Ordinal);
                foreach (var row in RowNormaliser.Rows(printed, names))
                {
                    if (lineKinds.TryAdd(row.Row, KindOf(row.Paragraph, spell)))
                    {
                        plain[row.Row] = row.Text;
                        section[row.Row] = row.Section;
                    }
                }
                var texts = lineKinds.Keys.ToList();
                lineRows.Add(texts);
                if (!cardRows.TryGetValue(card.Name, out var rowSet)) cardRows[card.Name] = rowSet = new HashSet<string>(StringComparer.Ordinal);
                if (!cardNodes.TryGetValue(card.Name, out var nodeSet)) cardNodes[card.Name] = nodeSet = [];
                if (!cardLines.TryGetValue(card.Name, out var shown)) cardLines[card.Name] = shown = [];
                foreach (var text in texts) shown.Add((number, text, section[text]));

                var recorded = valid ? record!.Lines.FirstOrDefault(l => l.Line == number) : null;
                var proved = recorded is { IsProved: true };
                var cites = proved && recorded!.ProvedBy.Any(p => Citation.IsMatch(p));
                var own = proved && recorded!.ProvedBy.Any(p => !Citation.IsMatch(p));
                var read = readBy.ContainsKey((card.Name, number)) || cites;
                if (!read) wholly = false;
                // A reader can read a line on a card that its per-card game cannot claim yet. Scoped rows
                // need a claim for that scope, since a reader of bare text cannot see the section.
                var keywordFamilies = lineKinds.ContainsValue(NodeSplitter.Keyword)
                    ? KeywordFamilies(card, printed, readBy.GetValueOrDefault((card.Name, number)), cites ? recorded!.ProvedBy : [])
                    : [];
                var lineNodes = new List<(string Row, IReadOnlyList<(string Kind, string Reading)> Nodes)>(texts.Count);
                open?.Lines.Add((printed, proved, lineNodes));

                foreach (var text in texts)
                {
                    rowSet.Add(text);
                    if (!nodeSplits.TryGetValue((plain[text], lineKinds[text]), out var split))
                        nodeSplits[(plain[text], lineKinds[text])] = split = NodeSplitter.Split(plain[text], lineKinds[text]);
                    lineNodes.Add((text, split));
                    var where = new Occurrence(card.Name, number, printed.Text, section[text]);
                    if (!rowOccurrences.TryGetValue(text, out var seen)) rowOccurrences[text] = seen = [];
                    seen.Add(where);
                    foreach (var node in split)
                    {
                        nodeSet.Add(node);
                        if (!nodeAcc.TryGetValue(node, out var who)) nodeAcc[node] = who = new NodeAcc();
                        who.Cards.Add(card.Name);
                        if (who.Lines.Add((card.Name, number))) who.Occurrences.Add(where);
                        if (record is not null) who.RecordCards.Add(card.Name);
                        var nodeRead = read;
                        if (node.Kind == NodeSplitter.Keyword)
                        {
                            who.KeywordRows.Add(text);
                            who.ReadingFamilies.UnionWith(keywordFamilies);
                            nodeRead = keywordFamilies.Count > 0;
                        }
                        if (nodeRead) who.ReadLines.Add((card.Name, number));
                        if (own && !nodeRead) who.OwnProvedLines.Add((card.Name, number));
                    }
                    if (!rows.TryGetValue(text, out var acc)) rows[text] = acc = new Acc(text);
                    acc.Lines++;
                    acc.Cards.Add(card.Name);
                    acc.Kinds[lineKinds[text]] = acc.Kinds.GetValueOrDefault(lineKinds[text]) + 1;
                    if (record is not null) acc.RecordCards.Add(card.Name);
                    if (readBy.TryGetValue((card.Name, number), out var reader)) acc.Readers.Add(reader);
                    if (!proved) continue;
                    acc.ProvedCards.Add(card.Name);
                    foreach (var proof in recorded!.ProvedBy)
                    {
                        if (Citation.Match(proof) is { Success: true } cited)
                        {
                            acc.Family = true;
                            acc.Cited[cited.Groups["name"].Value] = acc.Cited.GetValueOrDefault(cited.Groups["name"].Value) + 1;
                        }
                        else acc.OwnTest = true;
                    }
                }
            }
            if (wholly) cardsRead++;
        }

        // L8: the families the rows name, with what the registry says of each.
        var standings = Standings(rows.Values.SelectMany(a => a.Cited.Keys.Concat(a.Readers))
            .Concat(nodeAcc.Values.SelectMany(n => n.ReadingFamilies)).Distinct(StringComparer.Ordinal),
            FamilyRegistry.Audited, FamilyRegistry.Cells, FamilyRegistry.IsRealGame);

        var built = new List<Row>(rows.Count);
        foreach (var acc in rows.Values)
        {
            var id = RowNormaliser.RowId(acc.Text);
            var family = acc.Cited.Count > 0 ? acc.Cited.OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.Ordinal).First().Key
                : acc.Readers.Count > 0 ? acc.Readers.OrderBy(r => r, StringComparer.Ordinal).First()
                : acc.Cards.Count >= 2 ? $"candidate:{id}" : Unique;
            // 9.2: "family proved" needs every family of the row's reading to have its six scenarios and every reading.
            var status = acc.Family && acc.Cited.Keys.All(c => standings[c].Proved) ? FamilyProved
                : acc.Family || (acc.OwnTest && acc.Readers.Count > 0) ? PerCardGames
                : acc.OwnTest ? ProvedOwnTest
                : acc.Readers.Count > 0 ? ReaderExists
                : acc.RecordCards.Count > 0 ? Implemented
                : NotStarted;
            var owner = owners.OwnerOf(id, acc.Text, family) ?? (family == Unique ? "" : Unowned);
            var examples = string.Join(" | ", acc.Cards.OrderBy(c => c, StringComparer.Ordinal).Take(3));
            var kind = acc.Kinds.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).First().Key;
            built.Add(new Row(id, acc.Text, family, kind, acc.Cards.Count, acc.Lines, acc.RecordCards.Count, acc.ProvedCards.Count, examples, status, owner));
        }
        built.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

        var families = built.GroupBy(r => r.Family.StartsWith("candidate:", StringComparison.Ordinal) ? "candidate" : r.Family, StringComparer.Ordinal)
            .Select(g =>
            {
                var done = g.Count(r => r.Done);
                var real = g.Key is not ("candidate" or Unique);
                // Only a family key assigns an owner to the family summary.
                var owner = !real ? "" : owners.OwnerOfFamily(g.Key) ?? Unowned;
                var status = !real ? "-" : done == g.Count() ? FamilyProved : g.Any(r => r.Status == PerCardGames) ? PerCardGames : ReaderExists;
                var kind = g.GroupBy(r => r.Kind).OrderByDescending(k => k.Sum(r => r.Lines)).ThenBy(k => k.Key, StringComparer.Ordinal).First().Key;
                if (!real || !standings.TryGetValue(g.Key, out var standing))
                    return new FamilyRow(g.Key, g.Count(), done, g.Sum(r => r.Cards), g.Sum(r => r.Lines), status, owner, kind, -1, 0, 0, 0, "-", "");
                return new FamilyRow(g.Key, g.Count(), done, g.Sum(r => r.Cards), g.Sum(r => r.Lines), status, owner, kind,
                    standing.Readings, standing.Passing, standing.Required, standing.Exclusions, standing.PerCardForm, standing.Blocks);
            })
            .OrderBy(f => f.Id, StringComparer.Ordinal).ToList();

        // Headline: rows done out of all rows, with cards and lines next to it. A line is done when every
        // ability on it (each keyword of a keyword list) is a done row.
        var doneRows = built.Where(r => r.Done).Select(r => r.Text).ToHashSet(StringComparer.Ordinal);
        var summary = new List<(string, int, int)>
        {
            ("rows", built.Count(r => r.Done), built.Count),
            // The measure of 1.0 (9.4): every line proved on that card, against the whole pool.
            (CardsPlayable, cardsDone, pool.Count(c => !c.IsAnotherPrinting)),
            ("lines", lineRows.Count(texts => texts.All(doneRows.Contains)), lineRows.Count),
            ("rows on 2 or more cards", built.Count(r => r.Done && r.Cards >= 2), built.Count(r => r.Cards >= 2)),
        };
        foreach (var kind in built.Select(r => r.Kind).Distinct().OrderBy(k => k, StringComparer.Ordinal))
            summary.Add(($"rows: {kind}", built.Count(r => r.Kind == kind && r.Done), built.Count(r => r.Kind == kind)));
        // Not progress: only the families a record already cites or a reader already reads exist, so this is
        // "proved / cited" of those, however much of the pool no family covers yet.
        var realFamilies = families.Where(f => f.Id is not ("candidate" or Unique)).ToList();
        summary.Add((FamiliesMetric, realFamilies.Count(f => f.Status == FamilyProved), realFamilies.Count));

        // L3: the same measure one level down. A card is wholly covered by units on k or more cards when every row
        // (or every node) it holds is on k or more cards; a card without rules text holds none and is not counted.
        var rowCards = built.ToDictionary(r => r.Text, r => r.Cards, StringComparer.Ordinal);
        var nodes = BuildNodes(nodeAcc, cardNodes, pool.Count, summary, cardRows, rowCards, standings);

        // L8, at the end so the history keeps its columns (catalog.sh --history): the gap between "cards playable" and a card
        // whose every row is done is per-card work; "wholly read" is the grammar's reach; rows on per-card games are the rows that
        // wait for a family's six scenarios; a one-off node is a reading on one card that no family reads.
        var printings = pool.Where(c => c.IsAnotherPrinting).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        summary.Add(("cards playable if checked", cardRows.Count(c => !printings.Contains(c.Key) && c.Value.All(doneRows.Contains)), pool.Count - printings.Count));
        summary.Add(("cards wholly read", cardsRead, pool.Count));
        summary.Add(("rows on per-card games", built.Count(r => r.Status == PerCardGames), built.Count));
        var oneOff = nodeAcc.Values.Where(n => n.Cards.Count == 1 && n.ReadLines.Count == 0).ToList();
        summary.Add(("one-off nodes", oneOff.Count(n => n.OwnProvedLines.Count == n.Lines.Count), oneOff.Count));

        summary.Add((OpenOneOffCards, openCards.Count(name => cardNodes.TryGetValue(name, out var held)
            && held.Any(n => nodeAcc[n].Cards.Count == 1)), openCards.Count));

        var next = BuildNext(built, rows, cardRows, cardNodes, nodeAcc, owners, doneRows);
        var nodeUnits = nodeAcc.Keys.ToDictionary(n => n, NodeUnit);
        var witnessed = nodeAcc.Where(n => n.Value.ReadLines.Any(l => !openCards.Contains(l.Card) && !printings.Contains(l.Card)))
            .Select(n => nodeUnits[n.Key]).ToHashSet(StringComparer.Ordinal);
        var needs = Needs(refused, built, gate, nodeUnits, witnessed);
        var plan = CatalogPartPlan.Build(needs);
        var (ranked, pairs) = Rank(next, needs, cardLines, owners, plan);
        owners.ThrowIfStale(built, ranked);
        var index = new Index(rowOccurrences,
            nodeAcc.ToDictionary(n => n.Key, n => n.Value.Occurrences), cardLines);
        return new Result(built, families, summary, nodes, ranked, pairs, index, owners) { Refused = needs, Parts = plan.Parts };
    }

    private static HashSet<string> KeywordFamilies(CardEntity card, PrintedLine line, string? claim, IReadOnlyList<string> proofs)
    {
        var families = new HashSet<string>(StringComparer.Ordinal);
        if (claim is not null) families.Add(claim);
        foreach (var proof in proofs)
            if (Citation.Match(proof) is { Success: true } cited)
                families.Add(cited.Groups["name"].Value);
        if (line.Section.Kind == SectionKind.None)
            foreach (var family in FamilyRegistry.LineFamilies)
                if (family.Reads(card, line.RecordText) && family.PlaysLine(card, line)) families.Add(family.Name);
        return families;
    }

    /// <summary>A refused card, its current record if any, and each printed line with the node readings of its rows.</summary>
    private sealed record RefusedLines(CardEntity Card, CardRecord? Record,
        List<(PrintedLine Printed, bool Proved, List<(string Row, IReadOnlyList<(string Kind, string Reading)> Nodes)> Rows)> Lines);

    private static string RowUnit(Row row) => row.Family switch
    {
        _ when row.Family == Unique => "one-off:" + row.Id,
        _ when row.Family.StartsWith("candidate:", StringComparison.Ordinal) => "row:" + row.Id,
        _ => "family:" + row.Family,
    };

    private static string NodeUnit((string Kind, string Reading) node) => "node:" + RowNormaliser.RowId(node.Kind + "\t" + node.Reading);

    /// <summary>#5889: what keeps each refused card refused: the units its open lines need, a missing definition, and what no
    /// unit of the list takes away (a family proof's <c>NotYet</c> entry, or characteristics that do not hold).</summary>
    private static List<CatalogUnlocks.Card> Needs(List<RefusedLines> refused, IReadOnlyList<Row> built,
        IReadOnlyDictionary<string, string> gate, IReadOnlyDictionary<(string Kind, string Reading), string> nodeUnits,
        IReadOnlySet<string> witnessed)
    {
        var rows = built.ToDictionary(r => r.Text, StringComparer.Ordinal);
        var needs = new List<CatalogUnlocks.Card>(refused.Count);
        foreach (var (card, record, printedLines) in refused)
        {
            var definition = NewCards.AwaitsDefinition(card.Name);
            var reason = gate[card.Name];
            var dropped = DroppedText(card.Name);
            var shell = reason.EndsWith("the engine does not run its rules text.", StringComparison.Ordinal);
            var exceptions = new SortedSet<string>(StringComparer.Ordinal);
            var lines = new List<CatalogUnlocks.Line>(printedLines.Count);
            foreach (var (printed, proved, lineRows) in printedLines)
            {
                var namesUnbuiltText = !proved && CatalogUnlocks.RefusalNames(card.Name, reason, dropped, printed.Text);
                var claims = proved || namesUnbuiltText ? []
                    : FamilyRegistry.LineFamilies.Where(f => f.WouldClaim(card, printed)).ToList();
                // A card a family's proof leaves out is held by that entry's item, not by the family.
                var familyException = false;
                foreach (var family in claims)
                    if (family.NotYet().TryGetValue(card.Name, out var entry))
                    {
                        familyException = true;
                        exceptions.Add(family.Name + " " + entry.Split(' ', 2)[0]);
                    }
                lines.Add(new CatalogUnlocks.Line(proved, claims.Count > 0, [.. lineRows.Select(r =>
                {
                    var row = rows[r.Row];
                    return new CatalogUnlocks.LineRow(RowUnit(row), row.Status == FamilyProved,
                        [.. r.Nodes.Select(n => nodeUnits[n])], row.Id, row.Status == ProvedOwnTest);
                })], printed.Number) { NamesUnbuiltText = namesUnbuiltText, FamilyException = familyException });
            }
            var need = CatalogUnlocks.Of(card.Name, definition, exceptions.Count > 0, lines, witnessed, shell);
            if (record?.Lines.Any(l => l.Line == 0 && l.IsProved) != true)
            {
                // Line 0: the characteristics proof claims it by itself, unless it lists the card or the built card differs.
                // A card with no definition is judged once it has one.
                var excepted = CharacteristicsInAGameTests.NotYet.TryGetValue(card.Name, out var entry);
                if (excepted) exceptions.Add("characteristics " + entry!.Split(' ', 2)[0]);
                if (excepted || (!definition && !PrintedStructure.IsProved(card.Name)))
                    need = need with { Holds = need.Holds | CatalogUnlocks.Hold.Characteristics };
            }
            needs.Add(need with { Exceptions = [.. exceptions] });
        }
        return needs;
    }

    /// <summary>The text a partial template bind of the card drops; empty when the card has none listed.</summary>
    private static string DroppedText(string name) =>
        PartialTemplateBinds.ImplementedCards.TryGetValue(name, out var bind)
        || PartialTemplateBinds.BuiltInDeckCards.TryGetValue(name, out bind) ? bind.DroppedText : "";

    /// <summary>Projects the part order through the rows that still need each reading. The #5889 unlock and pair
    /// counts describe the original units independently of the projection.</summary>
    private static (List<Unit> Next, List<Pair> Pairs) Rank(List<Unit> units, List<CatalogUnlocks.Card> needs,
        Dictionary<string, List<(int Line, string Row, LineSection Section)>> cardLines, Owners owners, CatalogPartPlan.Plan plan)
    {
        var awaiting = needs.Where(n => n.NeedsDefinition).ToList();
        if (awaiting.Count > 0)
        {
            var share = awaiting.OrderBy(n => n.Name, StringComparer.Ordinal).Sum(n => 1.0 / n.Blockers.Count);
            units.Add(new Unit(CatalogUnlocks.Definition, "definition", CatalogUnlocks.DefinitionText, awaiting.Count,
                awaiting.Sum(n => cardLines.GetValueOrDefault(n.Name, []).Select(l => l.Line).Distinct().Count()),
                awaiting.Count(n => n.Rows.Count == 0), Math.Round(share, 3), owners.DefinitionOwner ?? Unowned));
        }
        var tally = CatalogUnlocks.Count(needs, units.Select(u => u.Id).ToHashSet(StringComparer.Ordinal));
        var partRanks = plan.Parts.Select((p, i) => (p.Id, Rank: i + 1))
            .ToDictionary(p => p.Id, p => p.Rank, StringComparer.Ordinal);
        var ranked = units.Select(u => u with
            {
                Unlocks = tally.Of(u.Id),
                PartRank = partRanks.TryGetValue(u.Id, out var rank) || plan.RowRanks.TryGetValue(u.Id, out rank) ? rank : null,
            }).Concat(RefusalGroups(needs))
            .OrderBy(u => u.PartRank ?? int.MaxValue)
            .ThenBy(u => u.PartRank is null ? u.Kind : "", StringComparer.Ordinal)
            .ThenByDescending(u => u.PartRank is null ? u.Unlocks : 0)
            .ThenByDescending(u => u.PartRank is null ? u.Share : 0)
            .ThenBy(u => u.Id, StringComparer.Ordinal).ToList();
        return (ranked, [.. tally.Pairs.Where(p => p.Cards >= PairsFrom).Select(p => new Pair(p.First, p.Second, p.Cards))]);
    }

    /// <summary>The refused cards no unit of the list stands for. A card with a reading still to read is left to the parts.</summary>
    internal static IEnumerable<Unit> RefusalGroups(IEnumerable<CatalogUnlocks.Card> needs)
    {
        var groups = needs.GroupBy(c => c.Held ? "held"
            : c.NeedsDefinition ? ""
            : c.NeedsWiring ? "wiring"
            : c.OnlyOwnProvedRows && c.Missing.Count == 0 ? "per-card proof"
            : c.NeedsCompositionOrProof ? "no open reading" : "", StringComparer.Ordinal);
        foreach (var group in groups.Where(g => g.Key.Length > 0))
        {
            var text = group.Key switch
            {
                "held" => "Resolve the holds listed in needs.tsv",
                "wiring" => "Build the rules text the engine leaves out",
                "per-card proof" => "Prove lines covered by another card's test",
                _ => "Complete the card from known readings, or prove it",
            };
            yield return new Unit("refusal:" + group.Key.Replace(' ', '-'), group.Key, text,
                group.Count(), group.Sum(c => c.OpenLines.Count), 0, 0, Unowned);
        }
    }

    /// <summary>The units not yet done (section 9.1, L8), ordered by <see cref="Rank"/>: families with rows left, candidate rows
    /// and candidate node readings. A card with a row no unit covers (a row on one card) completes with no unit; that row blocks it.</summary>
    private static List<Unit> BuildNext(IReadOnlyList<Row> built, Dictionary<string, Acc> rows, Dictionary<string, HashSet<string>> cardRows,
        Dictionary<string, HashSet<(string Kind, string Reading)>> cardNodes, Dictionary<(string Kind, string Reading), NodeAcc> nodeAcc,
        Owners owners, HashSet<string> doneRows)
    {
        var left = cardRows.ToDictionary(c => c.Key, c => c.Value.Count(r => !doneRows.Contains(r)), StringComparer.Ordinal);
        var units = new List<Unit>();

        Unit OfRows(string id, string kind, string text, IReadOnlyCollection<Row> members, string owner)
        {
            var cards = members.SelectMany(r => rows[r.Text].Cards).Distinct(StringComparer.Ordinal).ToList();
            var inUnit = cards.ToDictionary(c => c, c => cardRows[c].Count(r => members.Any(m => m.Text == r)), StringComparer.Ordinal);
            var completes = cards.Count(c => inUnit[c] == left[c]);
            var share = cards.OrderBy(c => c, StringComparer.Ordinal).Sum(c => (double)inUnit[c] / left[c]);
            return new Unit(id, kind, text, cards.Count, members.Sum(r => r.Lines), completes, Math.Round(share, 3), owner);
        }

        foreach (var group in built.Where(r => !r.Done && r.Family is not (Unique) && !r.Family.StartsWith("candidate:", StringComparison.Ordinal))
                     .GroupBy(r => r.Family, StringComparer.Ordinal))
            units.Add(OfRows("family:" + group.Key, "family", group.Key, [.. group], owners.OwnerOfFamily(group.Key) ?? Unowned));
        foreach (var row in built.Where(r => !r.Done && r.Family.StartsWith("candidate:", StringComparison.Ordinal)))
            units.Add(OfRows("row:" + row.Id, "candidate row", row.Text, [row], row.Owner));

        var familyRows = built.Where(r => r.Family != Unique && !r.Family.StartsWith("candidate:", StringComparison.Ordinal))
            .Select(r => r.Text).ToHashSet(StringComparer.Ordinal);
        var candidateRows = built.Where(r => !r.Done && r.Family.StartsWith("candidate:", StringComparison.Ordinal))
            .Select(r => r.Text).ToHashSet(StringComparer.Ordinal);
        foreach (var (node, who) in nodeAcc.Where(n => n.Value.Cards.Count >= 2))
        {
            // A keyword can be the same work as its whole-line units or one identical open candidate row (#5888).
            // A reading with uncovered occurrences still represents work across those rows.
            if (node.Kind == NodeSplitter.Keyword && (who.ReadWhole || who.KeywordRows.All(familyRows.Contains)
                || (who.KeywordRows.SetEquals([node.Reading]) && candidateRows.Contains(node.Reading)))) continue;
            var completes = who.Cards.Count(c => cardNodes[c].Count == 1);
            var share = who.Cards.OrderBy(c => c, StringComparer.Ordinal).Sum(c => 1.0 / cardNodes[c].Count);
            units.Add(new Unit(NodeUnit(node), "candidate node", node.Kind + ": " + node.Reading,
                who.Cards.Count, who.Lines.Count, completes, Math.Round(share, 3), ""));
        }

        return units;
    }

    private static List<NodeRow> BuildNodes(
        Dictionary<(string Kind, string Reading), NodeAcc> acc,
        Dictionary<string, HashSet<(string Kind, string Reading)>> cardNodes, int poolSize,
        List<(string, int, int)> summary, Dictionary<string, HashSet<string>> cardRows, Dictionary<string, int> rowCards,
        Dictionary<string, Standing> standings)
    {
        foreach (var k in Thresholds)
        {
            summary.Add(($"cards wholly covered by rows on {k} or more cards", cardRows.Values.Count(rs => rs.All(r => rowCards[r] >= k)), poolSize));
            summary.Add(($"cards wholly covered by node readings on {k} or more cards", cardNodes.Values.Count(ns => ns.All(n => acc[n].Cards.Count >= k)), poolSize));
        }
        foreach (var k in Thresholds)
            summary.Add(($"node readings on {k} or more cards", acc.Count(a => a.Value.Cards.Count >= k), acc.Count));
        summary.Add(("node readings on one card", acc.Count(a => a.Value.Cards.Count == 1), acc.Count));
        summary.Add(("cards holding a node reading on one card only", cardNodes.Values.Count(ns => ns.Any(n => acc[n].Cards.Count == 1)), poolSize));

        var completes = new Dictionary<(string Kind, string Reading), int>();
        foreach (var held in cardNodes.Values.Where(ns => ns.All(n => acc[n].Cards.Count >= CompletesAt)))
            foreach (var n in held) completes[n] = completes.GetValueOrDefault(n) + 1;

        var list = new List<NodeRow>(acc.Count);
        foreach (var ((kind, reading), who) in acc)
        {
            var id = RowNormaliser.RowId(kind + "\t" + reading);
            var family = who.Cards.Count >= 2 ? $"candidate:{id}" : Unique;
            var examples = string.Join(" | ", who.Cards.OrderBy(c => c, StringComparer.Ordinal).Take(3));
            var status = kind == NodeSplitter.Keyword && who.ReadWhole
                ? who.ReadingFamilies.All(f => standings[f].Proved) ? FamilyProved : ReaderExists
                : who.RecordCards.Count > 0 ? Implemented : NotStarted;
            list.Add(new NodeRow(id, kind, reading, family, CrudeSplit, who.Cards.Count, who.RecordCards.Count,
                completes.GetValueOrDefault((kind, reading)), examples, status));
        }
        list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return list;
    }

    private static bool IsSpell(string typeLine)
    {
        var types = TypeLineParser.Parse(typeLine ?? "").Types;
        return types.Contains(CardType.Instant) || types.Contains(CardType.Sorcery);
    }

    /// <summary>keyword, triggered, activated, static, spell, mana or replacement (section 9.1).</summary>
    public static string KindOf(string line, bool spell)
    {
        var first = OracleLines.Classify(line, spell).FirstOrDefault();
        var kind = first?.Kind switch
        {
            LineKind.Keyword => "keyword",
            LineKind.Mana => "mana",
            LineKind.Activated or LineKind.Loyalty => "activated",
            LineKind.Triggered or LineKind.Chapter => "triggered",
            LineKind.SpellText => "spell",
            _ => "static",
        };
        if (kind is "static" or "spell" && Regex.IsMatch(line, @"\binstead\b|\benters( the battlefield)?( tapped| with|\b)|\bwould\b"))
            return "replacement";
        return kind;
    }

    // ---- the files ----------------------------------------------------------

    public static string FormatRows(Result r) =>
        RowsHeader + "\n" + string.Concat(r.Rows.Select(x => string.Join('\t',
            x.Id, x.Text, x.Family, x.Kind, "", x.Cards.ToString(CultureInfo.InvariantCulture), x.Lines.ToString(CultureInfo.InvariantCulture),
            x.RecordCards.ToString(CultureInfo.InvariantCulture), x.ProvedCards.ToString(CultureInfo.InvariantCulture),
            x.Examples, x.Status, x.Owner, "") + "\n"));

    public static string FormatFamilies(Result r) => FormatFamilies(r, FamilyRegistry.LineFamilies, FamilyLines.Sources);

    /// <summary>The families file for these readers and game classes: the last four columns come from them, so a family
    /// added, renamed or removed in the code changes its row and no document.</summary>
    internal static string FormatFamilies(Result r, IReadOnlyList<WholeLineFamily> readers, IEnumerable<Type> plays)
    {
        var index = FamilyColumns.Of(readers, plays);
        return FamiliesHeader + "\n" + string.Concat(r.Families.Select(x =>
        {
            var real = x.CellsRequired > 0 || x.PerCardForm != "-";
            var columns = index(x.Id);
            return string.Join('\t',
                x.Id, x.Rows.ToString(CultureInfo.InvariantCulture), x.RowsDone.ToString(CultureInfo.InvariantCulture),
                x.Cards.ToString(CultureInfo.InvariantCulture), x.Lines.ToString(CultureInfo.InvariantCulture), x.Status, x.Owner,
                x.Kind, x.Readings < 0 ? "" : x.Readings.ToString(CultureInfo.InvariantCulture),
                real ? $"{x.CellsPassing.ToString(CultureInfo.InvariantCulture)}/{x.CellsRequired.ToString(CultureInfo.InvariantCulture)}" : "-",
                real ? x.Exclusions.ToString(CultureInfo.InvariantCulture) : "-", x.PerCardForm, x.Blocks,
                columns.Rules, columns.Partitions, columns.Reader, columns.Games) + "\n";
        }));
    }

    public static string FormatNext(Result r) =>
        NextHeader + "\n" + string.Concat(r.Next.Select((x, i) => string.Join('\t',
            (i + 1).ToString(CultureInfo.InvariantCulture), x.Id, x.Kind, x.Unlocks.ToString(CultureInfo.InvariantCulture),
            x.Completes.ToString(CultureInfo.InvariantCulture),
            x.Share.ToString("0.000", CultureInfo.InvariantCulture), x.Cards.ToString(CultureInfo.InvariantCulture),
            x.Lines.ToString(CultureInfo.InvariantCulture), x.Owner, x.Text, x.PartRank?.ToString(CultureInfo.InvariantCulture)) + "\n"));

    public static string FormatPairs(Result r)
    {
        var text = r.Next.ToDictionary(u => u.Id, u => u.Text, StringComparer.Ordinal);
        return PairsHeader + "\n" + string.Concat(r.Pairs.Select((x, i) => string.Join('\t',
            (i + 1).ToString(CultureInfo.InvariantCulture), x.First, x.Second, x.Unlocks.ToString(CultureInfo.InvariantCulture),
            text[x.First], text[x.Second]) + "\n"));
    }

    // ---- the inventory (section 9.3, 10.2) -----------------------------------

    public const string InventoryVariable = "MAJIK_CATALOG_INVENTORY";
    public const string InventoryOutVariable = "MAJIK_CATALOG_INVENTORY_OUT";

    /// <summary>
    /// <c>tools/catalog.sh --inventory &lt;id&gt;...</c>: for each row id or node id, every card that prints it, the distinct values the
    /// printed lines have where the row has <c>N</c> and <c>{M}</c>, the other lines and sections of each card, each card's record
    /// status and how the card is built today. How a card is built is read from the name routes (a definition, a JSON definition,
    /// a factory, an inline fallback); a card with none is built from its printed text by a template (instants and sorceries) or by
    /// binders (the rest), and a card with none of these and no record is not built at all.
    /// </summary>
    public static string Inventory(Result result, IEnumerable<string> ids)
    {
        var pool = Pool().ToDictionary(c => c.Name, StringComparer.Ordinal);
        var records = CardRecords.All;
        var text = new StringBuilder();
        foreach (var id in ids)
        {
            var row = result.Rows.FirstOrDefault(r => r.Id == id);
            var node = row is null ? result.Nodes.FirstOrDefault(n => n.Id == id) : null;
            if (row is null && node is null)
            {
                text.Append(CultureInfo.InvariantCulture, $"## {id}: no row or node reading has this id\n\n");
                continue;
            }
            var where = row is not null ? result.Index.Rows[row.Text] : result.Index.Nodes[(node!.Kind, node.Reading)];
            var cards = where.Select(o => o.Card).Distinct(StringComparer.Ordinal).OrderBy(c => c, StringComparer.Ordinal).ToList();
            text.Append(row is not null
                ? $"## row {id}: {row.Text}\nfamily {row.Family}; status {row.Status}; {row.Cards} cards, {row.Lines} lines; owner {(row.Owner.Length == 0 ? "-" : row.Owner)}\n\n"
                : $"## node {id}: {node!.Kind}: {node.Reading}\nfamily {node.Family}; status {node.Status}; {node.Cards} cards\n\n");

            if (row is not null)
            {
                var values = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var o in where)
                {
                    var names = new[] { o.Card }.Concat(o.Card.Split(" // ")).Concat(pool[o.Card].Faces.Select(f => f.Name));
                    var set = RowNormaliser.Parameters(o.Printed, names);
                    var key = set.Count == 0 ? "(none)" : string.Join(", ", set);
                    values[key] = values.GetValueOrDefault(key) + 1;
                }
                text.Append("distinct printed values (costs, then numbers), with the lines that print them:\n");
                foreach (var (value, count) in values.OrderByDescending(v => v.Value).ThenBy(v => v.Key, StringComparer.Ordinal))
                    text.Append(CultureInfo.InvariantCulture, $"- {value}: {count}\n");
                text.Append('\n');
            }

            text.Append("| card | line | section | record | built today | other lines |\n| --- | ---: | --- | --- | --- | --- |\n");
            foreach (var card in cards)
            {
                var entity = pool[card];
                var record = records.GetValueOrDefault(card);
                var valid = record is not null && string.Equals(record.TextHash, CardRecords.TextHash(entity), StringComparison.Ordinal);
                var status = record is null ? "no record" : !valid ? "stale record"
                    : $"{record.Lines.Count(l => l.IsProved)}/{record.Lines.Count} lines proved{(CardRecords.Judge(entity, record) is null ? ", playable" : "")}";
                var mine = where.Where(o => o.Card == card).ToList();
                var others = result.Index.Lines.GetValueOrDefault(card, [])
                    .Where(l => !(row is not null && l.Row == row.Text))
                    .Select(l => $"{l.Line}{(l.Section.Kind == SectionKind.None ? "" : $" [{l.Section}]")}: {Cut(l.Row)}").Take(12).ToList();
                var lineCount = result.Index.Lines.GetValueOrDefault(card, []).Select(l => l.Line).Distinct().Count();
                text.Append(CultureInfo.InvariantCulture,
                    $"| {card} | {string.Join(", ", mine.Select(o => o.Line).Distinct())} | {string.Join(", ", mine.Select(o => o.Section.ToString()).Distinct())} | {status} | {BuiltToday(entity, record is not null)} | {string.Join(" / ", others).Replace("|", "\\|")}{(lineCount > others.Count + mine.Select(o => o.Line).Distinct().Count() ? " / ..." : "")} |\n");
            }
            text.Append('\n');
        }
        return text.ToString();
    }

    private static string Cut(string row) => row.Length <= 60 ? row : row[..57] + "...";

    private static string BuiltToday(CardEntity card, bool hasRecord)
    {
        if (NamedCardFactory.DefinitionOf(card.Name) is not null) return "definition";
        if (NamedCardFactory.GeneratedJsonCardNames.Contains(card.Name)) return "json definition";
        if (ImplementedCardNames.InlineFallbackNames.Contains(card.Name)) return "inline";
        if (ImplementedCardNames.HasRealFactory(card.Name)) return "factory";
        if (!hasRecord) return "not at all";
        return IsSpell(card.TypeLine) ? "template" : "binder";
    }

    public static string FormatNodes(Result r) =>
        NodesHeader + "\n" + string.Concat(r.Nodes.Select(x => string.Join('\t',
            x.Id, x.Kind, x.Reading, x.Family, x.Source, x.Cards.ToString(CultureInfo.InvariantCulture),
            x.RecordCards.ToString(CultureInfo.InvariantCulture), x.Completes.ToString(CultureInfo.InvariantCulture),
            x.Examples, x.Status) + "\n"));

    public static string FormatSummary(Result r) =>
        SummaryHeader + "\n" + string.Concat(r.Summary.Select(x => string.Join('\t', x.Metric,
            x.Done.ToString(CultureInfo.InvariantCulture), x.Total.ToString(CultureInfo.InvariantCulture)) + "\n"));

    // ---- catalog owner declarations ----------------------------------------

    /// <summary>
    /// The declared board items, with exact row, longest printed prefix, then family precedence.
    /// </summary>
    public sealed class Owners
    {
        private readonly Dictionary<string, (string Kind, string Value, string Owner, string Origin)> _entries =
            new(StringComparer.Ordinal);

        internal void Add(string key, int issue, string origin)
        {
            if (issue <= 0) throw new InvalidOperationException($"{origin}: expected a positive public issue number.");
            var colon = key.IndexOf(':');
            var kind = colon < 0 ? "" : key[..colon];
            var value = key[(colon + 1)..];
            var valid = kind switch
            {
                "row" => Regex.IsMatch(value, @"\A[0-9a-f]{12}\z"),
                "family" => Regex.IsMatch(value, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z"),
                "starts" => !string.IsNullOrWhiteSpace(value) && value.IndexOfAny(['\t', '\r', '\n']) < 0,
                "unit" => value == CatalogUnlocks.Definition,
                _ => false,
            };
            if (!valid)
                throw new InvalidOperationException($"{origin}: invalid owner key '{key}'; use row:<id>, starts:<text>, family:<id> or unit:definition.");
            if (_entries.TryGetValue(key, out var first))
                throw new InvalidOperationException($"Duplicate catalog owner key '{key}' in {first.Origin} and {origin}.");
            _entries.Add(key, (kind, value, FormattableString.Invariant($"#{issue}"), origin));
        }

        internal IEnumerable<(string Key, string Owner)> Entries => _entries.Select(e => (e.Key, e.Value.Owner));

        internal string Format() => "key\towner\n" +
            string.Concat(Entries.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{e.Key}\t{e.Owner}\n"));

        public string? OwnerOf(string id, string text, string family) =>
            _entries.Values.FirstOrDefault(e => e.Kind == "row" && e.Value == id).Owner
            ?? _entries.Values.Where(e => e.Kind == "starts" && text.StartsWith(e.Value, StringComparison.Ordinal))
                .OrderByDescending(e => e.Value.Length).Select(e => e.Owner).FirstOrDefault()
            ?? OwnerOfFamily(family);

        public string? OwnerOfFamily(string family) => _entries.Values.FirstOrDefault(e => e.Kind == "family" && e.Value == family).Owner;

        public string? DefinitionOwner => _entries.Values.FirstOrDefault(e => e.Kind == "unit" && e.Value == CatalogUnlocks.Definition).Owner;

        /// <summary>An entry that matches no row, family or definition unit is stale.</summary>
        public void ThrowIfStale(IReadOnlyList<Row> rows, IReadOnlyList<Unit> units)
        {
            var stale = _entries.Values.Where(e => e.Kind switch
            {
                "row" => !rows.Any(r => r.Id == e.Value),
                "starts" => !rows.Any(r => r.Text.StartsWith(e.Value, StringComparison.Ordinal)),
                "family" => !rows.Any(r => r.Family == e.Value),
                "unit" => e.Value != CatalogUnlocks.Definition || !units.Any(u => u.Id == e.Value),
                _ => true,
            }).Select(e => $"{e.Kind}:{e.Value}").ToList();
            if (stale.Count > 0)
                throw new InvalidOperationException("Catalog owner declarations match no row, family or unit: " + string.Join(", ", stale));
        }
    }
}

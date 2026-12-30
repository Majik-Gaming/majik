using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.TestSupport;
using Records = Majik.Core.Api.Tests.DeckValidation.DeckValidation;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The cards the families of whole printed lines read (#5374, step L2 of the
/// line-shape proof design): every card with a definition, and every card of
/// the pool built from its text alone that a player's game builds, that no rule
/// but the done record refuses, and whose every rules line a family reads or a
/// test claims. Such a card is made of lines already proved, so its record can
/// be complete; a family claims a line of it only once a game has played the
/// line from the card as the engine builds it by name. One with no record that
/// no test names is not released: two merged changes can read its last lines
/// though neither lists it. It stays refused until its definition is written,
/// and <c>tools/catalog.sh --releasable</c> names it. A card another rule
/// refuses is left to that rule: it is listed (<see cref="Refused"/>), never
/// played here. A reversible printing is no card of its own: its record is the
/// card it prints twice.
/// </summary>
public static class FamilyCards
{
    private static readonly Lazy<Pool> Split = new(Divide);

    /// <summary>The cards the families read.</summary>
    public static IReadOnlyList<CardEntity> Rows() => Split.Value.Read;

    /// <summary>Whether a factory someone wrote by hand builds this card. A generated definition is not one: a family's
    /// game of a form the factories do not share asks this.</summary>
    public static bool HandWritten(string name) =>
        EmbeddedCardRepository.HasFactory(name) && !GeneratedCardInventory.Contains(name);

    /// <summary>The pool cards built from text alone that another rule refuses
    /// (a card that does not build by name, a vanilla shell with rules text, a
    /// printed way to cast that is never offered, text the engine does not run),
    /// each with the reason that rule gives.</summary>
    public static IReadOnlyDictionary<string, string> Refused() => Split.Value.Refused;

    /// <summary>The cards built from text alone, no rule but the record refuses,
    /// that have a line no family reads and no test claims: what is left to do.</summary>
    public static IReadOnlyList<CardEntity> PartlyRead() => Split.Value.Partly;

    /// <summary>Every card of the pool a player's game refuses at two seats (<c>CardPlayability</c>), with the reason: the
    /// pass <see cref="Rows"/> is divided by, kept for the catalog (#5889).</summary>
    public static IReadOnlyDictionary<string, string> Gate() => Split.Value.Gate;

    /// <summary>The cards of <see cref="Rows"/> with no rules text: line 0 is all there is to prove.</summary>
    public static IEnumerable<CardEntity> WithoutRulesText() => Rows().Where(r => Records.Lines(r).All(l => l.Line == 0));

    private static readonly Lazy<IReadOnlyList<(CardEntity Card, IReadOnlyList<PrintedLine> Lines)>> Printed = new(() =>
        [.. EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Select(card => (card, (IReadOnlyList<PrintedLine>)[.. PrintedLines.Of(card).Where(l => l.Number > 0)]))]);

    /// <summary>Every card of the pool with its printed lines (line 0 left out).</summary>
    public static IReadOnlyList<(CardEntity Card, IReadOnlyList<PrintedLine> Lines)> PoolLines() => Printed.Value;

    internal static bool ReleaseUses(WholeLineFamily family)
    {
        var filter = CardFilter.Current;
        if (!filter.IsActive) return true;

        var prefixes = family.CitationNames.Select(name => CardRecords.FamilyProofPrefix + name + "(").ToArray();
        // A recorded claim is relevant even if the reader can no longer read its line.
        return filter.Names.Select(EmbeddedCardRepository.Shared.GetByName).OfType<CardEntity>().Any(row =>
            CardRecords.All.TryGetValue(row.Name, out var record) && record.Lines.SelectMany(line => line.ProvedBy)
                .Any(citation => prefixes.Any(prefix => citation.StartsWith(prefix, StringComparison.Ordinal)))
            || PrintedLines.Of(row).Any(line => line.Number > 0 && family.Read(row, line) is not null));
    }

    /// <summary>The numbers of the lines of a card that some family reads whole
    /// (a line of the printed lines, line 0 not counted), and its proof plays.</summary>
    public static IReadOnlySet<int> LinesRead(CardEntity row)
    {
        var read = new HashSet<int>();
        foreach (var line in PrintedLines.Of(row).Where(l => l.Number > 0))
        {
            if (FamilyRegistry.LineFamilies.Any(f => f.Reads(row, line.RecordText) && f.PlaysLine(row, line))) read.Add(line.Number);
        }
        return read;
    }

    /// <summary>Whether <see cref="Rows"/> has this card, judged for this card alone until the whole pool has been divided:
    /// that takes many seconds.</summary>
    public static bool IsRow(CardEntity row) => Split.IsValueCreated ? Names.Value.Contains(row.Name) : Judged.GetOrAdd(row.Name, _ =>
        OutsideAnyTest.Run(() => Judge(row, Majik.Core.Api.CardPlayability.RefusedIn([row.Name], EmbeddedCardRepository.Shared)
            .Select(r => r.Reason).FirstOrDefault(), Attributed.Value) == Verdict.Read));

    private static readonly Lazy<HashSet<string>> Names = new(() => Rows().Select(r => r.Name).ToHashSet(StringComparer.Ordinal));

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Judged = new(StringComparer.Ordinal);

    private static readonly Lazy<HashSet<(string, int)>> Attributed = new(() => Records.Attributed().Select(a => a.Item1).ToHashSet());

    internal enum Verdict { Reprint, Read, Refused, Partly, Unreleased }

    // The cards that have a record, and those a test names: a claim of one of their lines, or an entry of a family's NotYet.
    private static readonly Lazy<HashSet<string>> Named = new(() =>
        [.. CardRecords.All.Keys, .. Attributed.Value.Select(claim => claim.Item1), .. FamilyLines.NotYetCards()]);

    private static Verdict Judge(CardEntity row, string? reason, HashSet<(string, int)> attributed) =>
        Judge(row, reason, attributed, Named.Value.Contains(row.Name));

    // Where one card falls, given why a player's game refuses it (null: it does not).
    internal static Verdict Judge(CardEntity row, string? reason, IReadOnlySet<(string Card, int Line)> attributed, bool named)
    {
        // A reversible printing is built as the card it prints twice and judged by that card's record.
        if (row.Layout == "reversible_card" && row.Faces.Count >= 2) return Verdict.Reprint;
        if (EmbeddedCardRepository.HasFactory(row.Name)) return Verdict.Read;
        // A verdict from either proof table must not hide lines from the families that prove them.
        if (reason is not null
            && reason != CardImplementation.NotProved(row.Name)?.Reason
            && reason != UnresolvedManaLines.RefusalOf(row.Name)?.Reason) return Verdict.Refused;
        var lines = LinesRead(row);
        if (!Records.Lines(row).Where(l => l.Line > 0).All(l => lines.Contains(l.Line) || attributed.Contains((row.Name, l.Line))))
            return Verdict.Partly;
        return named ? Verdict.Read : Verdict.Unreleased;
    }

    private sealed record Pool(IReadOnlyList<CardEntity> Read, IReadOnlyDictionary<string, string> Refused, IReadOnlyList<CardEntity> Partly,
        IReadOnlyDictionary<string, string> Gate);

    // Building the pool reports a fault for each flashback cost the engine cannot pay;
    // that is no test's.
    private static Pool Divide() => OutsideAnyTest.Run(() =>
    {
        var repo = EmbeddedCardRepository.Shared;
        var read = new List<CardEntity>();
        var partly = new List<CardEntity>();
        var refused = new Dictionary<string, string>(StringComparer.Ordinal);
        var gate = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var chunk in repo.Search(null, implementedOnly: false, limit: int.MaxValue).Chunk(2000))
        {
            var why = Majik.Core.Api.CardPlayability.RefusedIn(chunk.Select(r => r.Name), repo)
                .ToDictionary(r => r.Name, r => r.Reason, StringComparer.Ordinal);
            foreach (var (name, reason) in why) gate[name] = reason;
            foreach (var row in chunk)
            {
                var reason = why.GetValueOrDefault(row.Name);
                switch (Judge(row, reason, Attributed.Value))
                {
                    case Verdict.Read: read.Add(row); break;
                    case Verdict.Refused: refused[row.Name] = reason!; break;
                    case Verdict.Partly: partly.Add(row); break;
                }
            }
        }
        return new Pool(read, refused, partly, gate);
    });
}

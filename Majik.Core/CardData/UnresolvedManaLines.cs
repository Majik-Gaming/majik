using System.Collections.Frozen;
using System.Globalization;

namespace Majik.Core.CardData;

/// <summary>CR 605.1a — the deck-built mana-line inventory, indexed once by printed card and face.</summary>
internal static class UnresolvedManaLines
{
    internal const string ResourceName = "Majik.Core.CardData.unresolved-mana-lines.tsv";
    internal const int TrackingIssue = 4074;

    private sealed record Gap(string Card, string Face, int Line, string Text, string Reason)
    {
        internal string RecordText => Face.Length == 0 ? Text : $"{Face}: {Text}";
    }

    private sealed record Index(
        FrozenDictionary<string, CardRefusal> Cards,
        FrozenDictionary<(string Card, string Face), CardRefusal> Faces);

    private static readonly Lazy<Index> Loaded = new(Load);

    internal static CardRefusal? RefusalOf(string printedName) => Loaded.Value.Cards.GetValueOrDefault(printedName);

    internal static CardRefusal? RefusalOfFace(string printedName, string face) =>
        Loaded.Value.Faces.GetValueOrDefault((printedName, face));

    private static Index Load()
    {
        using var stream = typeof(UnresolvedManaLines).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Missing embedded mana inventory {ResourceName}.");
        using var reader = new StreamReader(stream);
        var rows = new List<Gap>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            if (line.Split('\t') is not [var card, var face, var number, var text, var reason]
                || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var printedLine)
                || string.IsNullOrWhiteSpace(reason))
                throw new InvalidDataException($"Malformed mana inventory row: {line}");
            rows.Add(new(card, face, printedLine, text, reason));
        }

        // A structural comparison can leave a mode unverified even when its
        // exact printed line has a current whole-line proof. Keep that row in
        // the inventory for comparison, without refusing the proved mode.
        var gaps = rows.GroupBy(row => row.Card, StringComparer.Ordinal).SelectMany(WithoutProvedLines).ToArray();
        return new(
            gaps.GroupBy(row => row.Card, StringComparer.Ordinal)
                .ToFrozenDictionary(group => group.Key, group => Refusal(group.Key, group), StringComparer.Ordinal),
            gaps.Where(row => row.Face.Length != 0).GroupBy(row => (row.Card, row.Face))
                .ToFrozenDictionary(group => group.Key, group => Refusal(group.Key.Card, group)));
    }

    private static IEnumerable<Gap> WithoutProvedLines(IGrouping<string, Gap> rows)
    {
        if (!CardRecords.All.TryGetValue(rows.Key, out var record)
            || EmbeddedCardRepository.Shared.GetByName(rows.Key) is not { } card
            || record.TextHash != CardRecords.TextHash(card)) return rows;

        return rows.Where(gap => PlainInventoryReason(gap.Reason) is null
            || !record.Lines.Any(line => line.IsProved && line.Line == gap.Line && line.Text == gap.RecordText));
    }

    private static CardRefusal Refusal(string card, IEnumerable<Gap> gaps)
    {
        var lines = string.Join(" / ", gaps.Select(gap =>
            $"\"{gap.Text}\" ({gap.Reason})"));
        var reasons = string.Join(" / ", gaps.Select(gap => PlainInventoryReason(gap.Reason) ?? gap.Reason).Distinct(StringComparer.Ordinal));
        return new(
            $"{card} is not implemented in full: unresolved mana ability text {lines} (#{TrackingIssue}).",
            $"A mana ability is not supported yet ({reasons}).");
    }

    private static string? PlainInventoryReason(string reason) => reason switch
    {
        "unverified output expression" => "the mana it can produce",
        "unverified cost component" => "part of its activation cost",
        "unverified restriction, condition, or rider" => "an extra effect or restriction",
        "no exact bound mode" => "the printed activation",
        "incomplete set of bound choices" => "some of the printed choices",
        _ => null,
    };
}

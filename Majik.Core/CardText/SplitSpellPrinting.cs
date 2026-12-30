using Majik.Core.CardData;
using Majik.Core.Game;

namespace Majik.Core.CardText;

/// <summary>Which printed split spell pairs the definition generator can read.</summary>
internal static class SplitSpellPrinting
{
    internal static bool IsOrdinarySpellPair(CardEntity row) =>
        IsSpellPair(row) && !row.ScryfallKeywords.Contains(SplitCards.FuseKeyword);

    // Rule 702.102a. Scryfall repeats the card-wide keyword on both faces.
    internal static bool IsFuseSpellPair(CardEntity row) =>
        IsSpellPair(row) && row.ScryfallKeywords.Contains(SplitCards.FuseKeyword)
        && row.Faces[0].Name != row.Faces[1].Name
        && row.Name == $"{row.Faces[0].Name} // {row.Faces[1].Name}"
        && row.Faces.All(face => !string.IsNullOrEmpty(face.ManaCost))
        && FuseMarkerCount(row.Faces[0]) == 1 && FuseMarkerCount(row.Faces[1]) == 1;

    internal static bool CanGenerateSpellPair(CardEntity row) =>
        IsSpellPair(row) && (row.ScryfallKeywords.Contains(SplitCards.FuseKeyword)
            ? IsFuseSpellPair(row) : FuseMarkerCount(row.Faces[0]) == 0 && FuseMarkerCount(row.Faces[1]) == 0);

    internal static bool IsFuseMarker(string text) => text == SplitCards.FuseKeyword;

    private static int FuseMarkerCount(CardEntityFace face) =>
        face.OracleText?.Split('\n').Count(line => LineSplitter.WithoutReminderText(line) == SplitCards.FuseKeyword) ?? 0;

    private static bool IsSpellPair(CardEntity row) =>
        row is { Layout: "split", Faces: [var left, var right] }
        && left.TypeLine is "Instant" or "Sorcery" && right.TypeLine is "Instant" or "Sorcery"
        && !row.ScryfallKeywords.Contains("Aftermath");
}

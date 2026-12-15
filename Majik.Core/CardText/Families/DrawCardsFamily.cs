using Majik.Core.CardData;

namespace Majik.Core.CardText;

/// <summary>
/// "Draw a card." / "Draw two cards." as the one line of an instant or sorcery (CR 121.1). The parameter is the
/// number of cards, 1 to 5.
/// </summary>
public sealed class DrawCardsFamily() : WholeLineFamily("draw-cards", "CR 121.1")
{
    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.IsInstantOrSorcery(card)
        && FixedDraw.Read(text) is { } n
            ? new LineReading(Name, n.ToString(System.Globalization.CultureInfo.InvariantCulture))
            : null;

    protected override string? PrintLine(LineReading reading) =>
        int.TryParse(reading.Parameters, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n)
        && n.ToString(System.Globalization.CultureInfo.InvariantCulture) == reading.Parameters
            ? FixedDraw.Print(n)
            : null;
}

/// <summary>The same fixed instruction on a spell and in an activated ability (CR 121.1).</summary>
internal static class FixedDraw
{
    private static readonly string[] Lines =
        ["Draw a card.", "Draw two cards.", "Draw three cards.", "Draw four cards.", "Draw five cards."];

    internal static int? Read(string text) => Array.IndexOf(Lines, text) is >= 0 and var i ? i + 1 : null;
    internal static string? Print(int count) => count > 0 && count <= Lines.Length ? Lines[count - 1] : null;
}

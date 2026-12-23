namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"a card", "two cards": the noun agrees with the number, so a number renders back to the words it was read
/// from.</summary>
internal static class CardCount
{
    // The engine's number words stop at five; a spell prints draws up to seven.
    private static readonly string[] MoreWords = ["six", "seven"];

    internal static int? Read(ReadOnlySpan<char> words)
    {
        if (words is "a card") return 1;
        if (!words.EndsWith(" cards", StringComparison.Ordinal)) return null;
        var word = words[..^" cards".Length].ToString();
        var count = LineText.NumberOf(word) is >= 0 and var known ? known
            : Array.IndexOf(MoreWords, word) is >= 0 and var more ? more + 6 : -1;
        return count > 1 ? count : null;
    }

    internal static string? Words(int count) =>
        count == 1 ? "a card"
        : count > 1 && (LineText.NumberWord(count) ?? (count is 6 or 7 ? MoreWords[count - 6] : null)) is { } word
            ? $"{word} cards" : null;
}

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"a card", "two cards": the noun agrees with the number, so a number renders back to the words it was read
/// from.</summary>
internal static class CardCount
{
    private const int StandardMaximum = 7;

    // The engine's number words stop at five; printed draws can be larger.
    private static readonly string[] MoreWords =
    [
        "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen",
        "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty",
    ];

    internal static int? Read(ReadOnlySpan<char> words, bool extended = false, bool additional = false)
    {
        if (additional ? words is "an additional card" : words is "a card") return 1;
        var ending = additional ? " additional cards" : " cards";
        if (!words.EndsWith(ending, StringComparison.Ordinal)) return null;
        var word = words[..^ending.Length].ToString();
        var count = LineText.NumberOf(word) is >= 0 and var known ? known
            : Array.IndexOf(MoreWords, word) is >= 0 and var more ? more + 6 : -1;
        return count > 1 && (extended || count <= StandardMaximum) ? count : null;
    }

    internal static string? Words(int count, bool extended = false, bool additional = false)
    {
        if (count == 1) return additional ? "an additional card" : "a card";
        if (count < 2 || (!extended && count > StandardMaximum)) return null;
        var word = LineText.NumberWord(count);
        if (word is null && count >= 6 && count < MoreWords.Length + 6) word = MoreWords[count - 6];
        return word is null ? null : word + (additional ? " additional cards" : " cards");
    }
}

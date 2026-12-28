namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"a card", "two cards": the noun agrees with the number, so a number renders back to the words it was read
/// from.</summary>
internal static class CardCount
{
    // The engine's number words stop at five; a spell prints draws up to seven.
    private static readonly string[] MoreWords = ["six", "seven"];

    internal static int? Read(ReadOnlySpan<char> words, bool additional = false)
    {
        if (additional ? words is "an additional card" : words is "a card") return 1;
        var ending = additional ? " additional cards" : " cards";
        if (!words.EndsWith(ending, StringComparison.Ordinal)) return null;
        var word = words[..^ending.Length].ToString();
        var count = LineText.NumberOf(word) is >= 0 and var known ? known
            : Array.IndexOf(MoreWords, word) is >= 0 and var more ? more + 6 : -1;
        return count > 1 ? count : null;
    }

    internal static string? Words(int count, bool additional = false) =>
        count == 1 ? additional ? "an additional card" : "a card"
        : count > 1 && (LineText.NumberWord(count) ?? (count is 6 or 7 ? MoreWords[count - 6] : null)) is { } word
            ? word + (additional ? " additional cards" : " cards") : null;
}

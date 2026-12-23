using System.Text.RegularExpressions;

namespace Majik.Core.Abilities;

/// <summary>
/// The "you may" instructions (CR 603.5) whose answer a player can give once for every time:
/// saying yes needs no further choice or payment, and does the same thing each time. An allow
/// list: anything not read here is asked every time. Left out on purpose: searches, sacrifices
/// and discards (a choice follows), targets and modes, "that creature" and "it" (another object
/// each time), and counts that are not fixed numbers.
/// </summary>
internal static partial class RememberableInstruction
{
    private const string Number = @"(?:a|an|one|two|three|four|five|six|\d+)";

    private const string Self =
        @"(?:this (?:creature|artifact|enchantment|land|permanent|planeswalker|Vehicle|Aura|Equipment)|~)";

    private const string Token =
        @"(?:\d+/\d+ )?(?:(?:white|blue|black|red|green|colorless)(?: and (?:white|blue|black|red|green))? )?"
        + @"(?:[A-Z][a-z]+ )*(?:artifact |enchantment )?(?:creature )?tokens?(?: with [a-z]+(?: and [a-z]+)*)?";

    [GeneratedRegex(
        @"^(?:draw (?:a card|" + Number + @" cards)"
        + @"|gain " + Number + @" life"
        + @"|put " + Number + @" (?:[+-]\d+/[+-]\d+|[a-z]+) counters? on " + Self
        + @"|untap " + Self
        + @"|mill (?:a card|" + Number + @" cards)"
        + @"|create " + Number + " " + Token
        + @"|have each opponent lose " + Number + @" life"
        + @"|return this card from your graveyard to (?:your hand|the battlefield(?: tapped)?))$")]
    private static partial Regex Allowed();

    /// <summary>Whether <paramref name="question"/> ("Kor Firewalker: gain 1 life?", the name
    /// then the printed instruction) is on the list.</summary>
    public static bool Matches(string question)
    {
        var colon = question.IndexOf(": ", StringComparison.Ordinal);
        if (colon < 0 || !question.EndsWith('?')) return false;
        var name = question[..colon];
        var instruction = question[(colon + 2)..^1];
        instruction = instruction.Replace(name, "~", StringComparison.Ordinal);
        // "Grist, the Hunger Tide" is "Grist" to its own text (CR 201.5).
        var comma = name.IndexOf(',', StringComparison.Ordinal);
        if (comma > 0) instruction = instruction.Replace(name[..comma], "~", StringComparison.Ordinal);
        return Allowed().IsMatch(instruction);
    }
}

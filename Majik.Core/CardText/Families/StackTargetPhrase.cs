using System.Text.RegularExpressions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "target spell", "target noncreature spell", "target spell with mana value 2 or less": one spell on the stack, described by
/// words that <see cref="TargetCandidateService"/> applies both as the target is chosen and as the spell resolves
/// (CR 115.1, 601.2c, 608.2b). The words are closed lists, so a restriction nothing applies (a subtype pair, "that targets
/// ...") is no phrase here; the requirement is described by the printed words themselves.
/// </summary>
internal static partial class StackTargetPhrase
{
    private const string Type = "(?:artifact|creature|enchantment|instant|sorcery|planeswalker)";
    private const string Color = "(?:white|blue|black|red|green)";

    // Card types (CR 205.2a), a type or colour left out, the colours (CR 105.2), "legendary" (CR 205.4a), a mana value
    // (CR 202.3) and "you don't control" (CR 109.5).
    [GeneratedRegex("^target "
        + "(?:(?:" + Color + "(?: or " + Color + ")?|multicolored|colorless|legendary|non(?:white|blue|black|red|green|artifact|enchantment)) )?"
        + "(?:(?:noncreature|" + Type + "(?: or " + Type + ")?|" + Type + ", " + Type + ", or " + Type + ") )?"
        + @"spell(?: with mana value (?:\d+|X)(?: or (?:less|greater))?)?(?: you don't control)?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    /// <summary>The requirement of <paramref name="phrase"/>, or null when it is not one of these.</summary>
    internal static TargetSpec? Read(string phrase) =>
        Printed().IsMatch(phrase) && TargetCandidateService.UnreadRestriction(phrase) is null ? TargetSpec.Target(phrase) : null;
}

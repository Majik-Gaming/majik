using System.Text.RegularExpressions;
using Majik.Core.CardData;

namespace Majik.Core.CardText;

/// <summary>
/// "{cost}: Regenerate this creature." (CR 602.1, 701.19a, 614.8): a mana cost, and the card itself by its kind or by its
/// name. The parameter is the cost as printed ("{1}{B/G}"), and <see cref="LineReading.Self"/> what the line calls the card.
/// A line of a section (a level band, CR 711) is conditional and is not read. The card built from its text binds the line
/// through the activated frame (<c>OracleActivatedAbilityBinder.BindPrinted</c>).
/// </summary>
public sealed partial class RegenerateSelfFamily : WholeLineFamily
{
    /// <summary>The partition of a cost of generic and coloured symbols only.</summary>
    public const string Plain = "plain";

    /// <summary>The partition of a cost with {S}, {C} or a hybrid symbol.</summary>
    public const string Special = "special";

    private const string Verb = ": Regenerate ";

    [GeneratedRegex(@"^(?<cost>(?:\{[^}]+\})+): Regenerate (?<self>~|this [a-z]+)\.$")]
    private static partial Regex Printed();

    public RegenerateSelfFamily() : base("regenerate-self", "CR 701.19a", "CR 614.8", "CR 602.1")
    {
        Info = Info with { Form = ProofForm.Scenarios, Item = "Majik-Gaming/majik#5906", Partitions = [Plain, Special] };
    }

    /// <summary>Whether this family reads <paramref name="line"/> of <paramref name="card"/>. The word test comes first: the
    /// binder asks this of every printed line with an activation.</summary>
    internal static bool IsLine(CardEntity card, string line) =>
        line.Contains(Verb, StringComparison.Ordinal) && Parse(line, card) is not null;

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Parse(text, card) is { } read ? new LineReading(Name, read.Cost, read.Self) : null;

    private static (string Cost, string Self)? Parse(string text, CardEntity? card)
    {
        if (card is null) return null;
        var line = LineText.Bare(text);
        if (Printed().Match(Normalised(line, card)) is not { Success: true } m) return null;
        var cost = m.Groups["cost"].Value;
        if (!Families.ManaCostFamily.IsCost(cost) || IsInASection(card, line)) return null;
        // Normalising writes "this creature" as the mark too: the words of the line say which it was.
        var printed = line[(line.IndexOf(Verb, StringComparison.Ordinal) + Verb.Length)..^1];
        return (cost, printed.StartsWith("this ", StringComparison.Ordinal) ? printed : OwnName);
    }

    // CR 711.2 — a line of a level band is only the card's while the level is in the band.
    private static bool IsInASection(CardEntity card, string line)
    {
        var printed = PrintedLines.Of(card).Where(l => l.Text == line).ToList();
        return printed.Count > 0 && printed.All(l => l.Section.Kind != SectionKind.None);
    }

    protected override string? PrintLine(LineReading reading) =>
        Families.ManaCostFamily.IsCost(reading.Parameters) && reading.Rest is null
        && reading.Self is { } self && (self == OwnName || self.StartsWith("this ", StringComparison.Ordinal))
            ? $"{reading.Parameters}{Verb}{self}."
            : null;

    protected override string? SelfOf(CardEntity? card) =>
        card is null ? null
        : PrintedLines.Of(card).Select(l => Parse(l.Text, card)).FirstOrDefault(r => r is not null)?.Self ?? OwnName;
}

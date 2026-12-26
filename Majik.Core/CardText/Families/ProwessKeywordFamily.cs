using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A line that is wholly a list of keywords with at least one prowess on a creature card (CR 702.108a: "Whenever you cast a
/// noncreature spell, this creature gets +1/+1 until end of turn"). Each instance triggers separately (CR 702.108b), so the
/// list keeps every printed instance. Flying, haste, menace and vigilance may stand beside it, once each; a list of those
/// alone is <see cref="CombatKeywordFamily"/>'s. Reminder text is not rules text (CR 207.2). A list with another keyword,
/// and a line that grants prowess or makes a token with it, is not this family's. The parameters are the keywords in
/// printed order, joined by ';'.
/// </summary>
public sealed class ProwessKeywordFamily : WholeLineFamily
{
    private const string Prowess = "prowess";

    /// <summary>The keywords the family reads beside prowess, as a citation names them.</summary>
    public static readonly IReadOnlyList<string> Companions = ["flying", "haste", "menace", "vigilance"];

    /// <summary>The partitions: a list with one prowess, and one with more than one.</summary>
    public const string Single = "single";

    /// <inheritdoc cref="Single"/>
    public const string Multiple = "multiple";

    public ProwessKeywordFamily() : base("prowess", "CR 702.108a", "CR 702.108b", "CR 207.2") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5924",
        Form = ProofForm.Scenarios,
        Partitions = [Single, Multiple],
    };

    private static readonly string[] Required = ["rowess"]; // Shared by "Prowess" and "prowess" in a list.

    protected override IReadOnlyList<string> RequiredWords => Required;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")) return null;
        var parts = LineText.Bare(text).Split(", ");
        // A printed list capitalises its first keyword only (CR 702 templating).
        var keywords = parts.Select((p, i) => Companions.Append(Prowess)
            .FirstOrDefault(k => p == (i == 0 ? Capitalised(k) : k))).OfType<string>().ToList();
        return keywords.Count == parts.Length && IsList(keywords)
            ? new LineReading(Name, string.Join(";", keywords))
            : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Keywords(reading) is { } keywords
            ? string.Join(", ", keywords.Select((k, i) => i == 0 ? Capitalised(k) : k))
            : null;

    /// <summary>One keyword for each printed instance, in printed order, named as the keyword markers name it.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Keywords(reading) is { } keywords
            ? new Seq<AbilityDef>(keywords.Select(k => (AbilityDef)new AbilityDef.Keyword(Capitalised(k))))
            : null;

    // The list a reading carries, or null when it is not one the family reads.
    private static string[]? Keywords(LineReading reading)
    {
        if (reading.Self is not null || reading.Rest is not null) return null;
        var keywords = reading.Parameters.Split(';');
        return IsList(keywords) && keywords.All(k => k == Prowess || Companions.Contains(k)) ? keywords : null;
    }

    // At least one prowess; a keyword beside it is printed once.
    private static bool IsList(IReadOnlyList<string> keywords) =>
        keywords.Contains(Prowess)
        && keywords.Where(k => k != Prowess).Distinct().Count() == keywords.Count(k => k != Prowess);

    private static string Capitalised(string keyword) => char.ToUpperInvariant(keyword[0]) + keyword[1..];
}

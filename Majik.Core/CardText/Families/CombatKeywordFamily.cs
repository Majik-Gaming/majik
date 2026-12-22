using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A line that is wholly a list of the evergreen combat keywords (flying, reach, vigilance, haste, lifelink, trample,
/// deathtouch, first strike, double strike, menace, defender; CR 702) on a creature card, or on a Vehicle the crew
/// family reads (it attacks and blocks once crewed, CR 301.7a, 702.122a). Reminder text is not rules text (CR 207.2). The parameters are the keywords in printed order, joined by ';'.
/// </summary>
public sealed class CombatKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    public CombatKeywordFamily() : base("combat-keyword", "CR 702", "CR 207.2", "CR 301.7a", "CR 702.122a")
    {
        Info = Info with
        {
            Item = "Majik-Gaming/majik#5882",
            Form = ProofForm.Scenarios,
            Partitions = Keywords,
            Exclusions =
            [
                new(Scenario.Replacement, "CR 702.9b, 509.1b, 614.1: flying changes which blocks are legal and produces no event", "flying"),
                new(Scenario.Replacement, "CR 702.17b, 509.1b, 614.1: reach permits a block and produces no event", "reach"),
                new(Scenario.Replacement, "CR 702.111b, 509.1b, 614.1: menace restricts which blocks are legal and produces no event", "menace"),
                new(Scenario.Replacement, "CR 702.3b, 508.1c, 614.1: defender restricts which attacks are legal and produces no event", "defender"),
                new(Scenario.Replacement, "CR 702.20b, 508.1f, 614.1: there is no tap event from attacking with vigilance", "vigilance"),
                new(Scenario.Replacement, "CR 702.10b–c, 508.1a, 614.1: haste permits declarations and activations and produces no event", "haste"),
            ],
        };
    }

    protected override bool ReadsInsetFaces => true;

    /// <summary>The keywords the family reads, as a citation names them.</summary>
    public static readonly IReadOnlyList<string> Keywords =
    [
        "flying", "reach", "vigilance", "haste", "lifelink", "trample",
        "deathtouch", "first strike", "double strike", "menace", "defender",
    ];

    private static readonly Regex Reminder = new(@"\s*\([^()]*\)", RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || card.TypeLine.Contains("//", StringComparison.Ordinal)) return null;
        var bare = Reminder.Replace(text, "").Trim();
        if (bare.Length == 0) return null;
        var parts = bare.Split(", ");
        var read = parts.Select((p, i) => Keywords.FirstOrDefault(k =>
            // A printed list capitalises its first keyword only (CR 702 templating).
            p == (i == 0 ? Capitalised(k) : k))).ToList();
        if (read.Any(k => k is null) || read.Distinct().Count() != read.Count) return null;
        // Asked last: only a line that is a keyword list has the card's other lines read.
        if (!LineText.BeforeDash(card.TypeLine).Contains("Creature", StringComparison.Ordinal) && !CrewFamily.Crews(card)) return null;
        return new LineReading(Name, string.Join(";", read));
    }

    protected override string? PrintLine(LineReading reading)
    {
        var keywords = reading.Parameters.Split(';');
        if (keywords.Any(k => !Keywords.Contains(k)) || keywords.Distinct().Count() != keywords.Length) return null;
        return string.Join(", ", keywords.Select((k, i) => i == 0 ? Capitalised(k) : k));
    }

    /// <summary>One keyword for each, named as the keyword markers name it ("First strike").</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PrintLine(reading) is null ? null : new Seq<AbilityDef>(
            reading.Parameters.Split(';').Select(k => (AbilityDef)new AbilityDef.Keyword(Capitalised(k))));

    private static string Capitalised(string keyword) => char.ToUpperInvariant(keyword[0]) + keyword[1..];

    /// <summary>The one writer of the keyword markers (#6076): every family whose line is a list of markers (the combat
    /// keywords, the static ones, "attacks each combat if able", the blocking restrictions, changeling, prowess, exalted)
    /// makes the same <see cref="AbilityDef.Keyword"/>, written as <c>WithKeyword("Name")</c>, so this family writes it
    /// for all of them and none of them has a writer of its own. Bloodthirst X uses this form: the definition builder
    /// restores X from Bloodthirst's reserved null value (CR 702.54b).</summary>
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is AbilityDef.Keyword { Value: null } keyword && !KeywordMarkers.IsNumbered(keyword.Name)
            ? new AbilitySourceCall($"WithKeyword({DefinitionLiterals.Literal(keyword.Name)})")
            : null;
}

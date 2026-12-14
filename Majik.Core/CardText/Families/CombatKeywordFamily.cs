using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A line that is wholly a list of the evergreen combat keywords (flying, reach, vigilance, haste, lifelink, trample,
/// deathtouch, first strike, double strike, menace, defender; CR 702) on a creature card. Reminder text is not rules
/// text (CR 207.2). The parameters are the keywords in printed order, joined by ';'.
/// </summary>
public sealed class CombatKeywordFamily : WholeLineFamily
{
    public CombatKeywordFamily() : base("combat-keyword", "CR 702", "CR 207.2")
    {
        Info = Info with { Item = "Majik-Gaming/majik#5882", Partitions = Keywords };
    }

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
        if (!card.TypeLine.Split('—')[0].Contains("Creature", StringComparison.Ordinal)) return null;
        var bare = Reminder.Replace(text, "").Trim();
        if (bare.Length == 0) return null;
        var parts = bare.Split(", ");
        var read = parts.Select((p, i) => Keywords.FirstOrDefault(k =>
            // A printed list capitalises its first keyword only (CR 702 templating).
            p == (i == 0 ? Capitalised(k) : k))).ToList();
        if (read.Any(k => k is null) || read.Distinct().Count() != read.Count) return null;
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
}

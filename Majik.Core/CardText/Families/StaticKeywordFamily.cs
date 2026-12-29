using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// Standalone hexproof or shroud on a permanent (CR 702.11b, 702.18a). The definition supplies the keyword that
/// <see cref="Rules.Targetability"/> checks at choice and resolution (CR 115, 608.2b).
/// </summary>
public sealed class StaticKeywordFamily : WholeLineFamily
{
    private const string Hexproof = "Hexproof";
    private const string Shroud = "Shroud";

    private static readonly IReadOnlyDictionary<string, string> Markers = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["hexproof"] = Hexproof,
        ["shroud"] = Shroud,
    };

    private static readonly IReadOnlyDictionary<string, string> Citations =
        Markers.ToDictionary(marker => marker.Value, marker => marker.Key, StringComparer.Ordinal);

    private static readonly string[] PermanentTypes =
        ["Artifact", "Battle", "Creature", "Enchantment", "Land", "Planeswalker"];

    /// <summary>The keywords this family's readings define.</summary>
    internal static IEnumerable<string> Names => Markers.Values;

    public StaticKeywordFamily() : base("static-keyword", "CR 207.2", "CR 702.11", "CR 702.18", "CR 115", "CR 608.2b")
    {
        if (!Markers.Values.All(KeywordEnforcement.Rows[KeywordEnforcement.Targeting].Contains))
            throw new InvalidOperationException("Static keyword readings require a targeting mechanism");

        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#5945",
            Exclusions = [new(Scenario.Replacement, "CR 702.11b, 702.18a, 115, 614.1: target legality creates no event to replace")],
        };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var start = text.AsSpan().TrimStart();
        if (card is null || !start.StartsWith(Hexproof, StringComparison.Ordinal)
            && !start.StartsWith(Shroud, StringComparison.Ordinal)) return null;
        var line = LineText.Bare(text);
        if (!Citations.TryGetValue(line, out var parameter) || !LineText.HasOneFace(card)
            || !PermanentTypes.Any(type => LineText.IsA(card, type)))
            return null;

        // A line printed only inside a section is conditional (CR 711.2).
        var printed = PrintedLines.Of(card).Where(printed => printed.Text == line).ToList();
        if (printed.Count > 0 && printed.All(printed => printed.Section.Kind != SectionKind.None)) return null;
        return new LineReading(Name, parameter);
    }

    protected override string? PrintLine(LineReading reading) =>
        reading.Self is null && reading.Rest is null ? Markers.GetValueOrDefault(reading.Parameters) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is { } marker ? new Seq<AbilityDef>([new AbilityDef.Keyword(marker)]) : null;
}

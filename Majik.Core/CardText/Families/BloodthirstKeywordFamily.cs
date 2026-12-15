using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>One standalone Bloodthirst ability on a single-face permanent (CR 702.54a–c, 207.2).</summary>
public sealed class BloodthirstKeywordFamily : WholeLineFamily
{
    public const string Fixed = "N";
    public const string Variable = "X";
    private const string Prefix = BloodthirstReplacement.Keyword + " ";

    public BloodthirstKeywordFamily() : base("bloodthirst", "CR 702.54a", "CR 702.54b", "CR 702.54c",
        "CR 614.1c", "CR 614.12", "CR 207.2") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6110",
        DependsOn = ["Majik-Gaming/majik#6109"],
        Form = ProofForm.Scenarios,
        Partitions = [Fixed, Variable],
        Wordings = ["an opponent", "your opponents"],
    };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        var line = LineText.Bare(text);
        if (!line.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var reading = new LineReading(Name, line[Prefix.Length..]);
        if (!TryValue(reading, out _) || card is null || card.Faces.Count > 1 || !LineText.HasOneFace(card)
            || !TypeLineParser.Parse(card.TypeLine).Types.Any(type => type is CardType.Artifact or CardType.Battle
                or CardType.Creature or CardType.Enchantment or CardType.Land or CardType.Planeswalker)) return null;

        // Sectioned text applies only in its section or on its face (CR 711.2, 712).
        if (PrintedLines.Of(card).Any(printed => printed.RecordText == line
                && (printed.Section.Kind != SectionKind.None || printed.Face is not null))) return null;

        return reading;
    }

    protected override string? PrintLine(LineReading reading) =>
        TryValue(reading, out _) ? Prefix + reading.Parameters : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && TryValue(reading, out var value)
            ? new Seq<AbilityDef>([new AbilityDef.Keyword(BloodthirstReplacement.Keyword) { Value = value }])
            : null;

    private static bool TryValue(LineReading reading, out int? value)
    {
        value = null;
        if (reading.Self is not null || reading.Rest is not null) return false;
        if (reading.Parameters == Variable) return true;
        if (!int.TryParse(reading.Parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || reading.Parameters != number.ToString(CultureInfo.InvariantCulture)) return false;

        value = number;
        return true;
    }
}

using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// Fixed Soulshift on one permanent face. The printed order keeps every instance (CR 702.46a–b).
/// The keyword runtime handles look-back and the held graveyard object (CR 603.10a, 400.7, 608.2b).
/// </summary>
/// <remarks>
/// Reads fixed positive values on single-face permanents (#5995).
/// </remarks>
public sealed class SoulshiftKeywordFamily : WholeLineFamily
{
    public const string One = "1";
    public const string GreaterThanOne = ">1";
    public const string Multiple = "multiple";

    public SoulshiftKeywordFamily() : base("soulshift", "CR 702.46a", "CR 702.46b", "CR 603.10a", "CR 400.7", "CR 608.2b") =>
        Info = Info with
        {
            Item = "Majik-Gaming/majik#5995",
            Form = ProofForm.Scenarios,
            Partitions = [One, GreaterThanOne, Multiple],
        };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.Contains(Soulshift.Keyword, StringComparison.Ordinal) || card is null
            || card.Faces.Count > 1 || !LineText.HasOneFace(card)) return null;

        var line = LineText.Bare(text);
        var parts = line.Split(", ");
        var values = new string[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            var prefix = i == 0 ? "Soulshift " : "soulshift ";
            if (!parts[i].StartsWith(prefix, StringComparison.Ordinal)
                || !TryValue(parts[i].AsSpan(prefix.Length), out _)) return null;
            values[i] = parts[i][prefix.Length..];
        }

        if (!TypeLineParser.Parse(card.TypeLine).Types.Any(type => type is
                CardType.Artifact or CardType.Battle or CardType.Creature or CardType.Enchantment or CardType.Land or CardType.Planeswalker))
            return null;
        if (PrintedLines.Of(card).Any(printed => printed.Text == line
                && (printed.Section.Kind != SectionKind.None || printed.Face is not null))) return null;

        return new LineReading(Name, string.Join(';', values));
    }

    protected override string? PrintLine(LineReading reading) =>
        Values(reading) is { } values
            ? string.Join(", ", values.Select((value, i) =>
                (i == 0 ? "Soulshift " : "soulshift ") + value.ToString(CultureInfo.InvariantCulture)))
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Values(reading) is { } values
            ? new Seq<AbilityDef>(values.Select(value => (AbilityDef)new AbilityDef.Keyword(Soulshift.Keyword) { Value = value }))
            : null;

    private static int[]? Values(LineReading reading)
    {
        if (reading.Self is not null || reading.Rest is not null) return null;
        var parts = reading.Parameters.Split(';');
        var values = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!TryValue(parts[i], out values[i])) return null;
        return values;
    }

    private static bool TryValue(ReadOnlySpan<char> text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
        && value > 0 && text.SequenceEqual(value.ToString(CultureInfo.InvariantCulture));
}

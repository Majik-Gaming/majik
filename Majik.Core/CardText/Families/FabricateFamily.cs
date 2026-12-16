using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// Reads fixed positive Fabricate values on single-face permanents (#5680, CR 702.123).
/// The citation keeps instances in printed order. The reader accepts only unscoped keyword paragraphs.
/// </summary>
public sealed class FabricateFamily : WholeLineFamily
{
    public FabricateFamily() : base("fabricate", "CR 702.123a", "CR 702.123b", "CR 207.2") =>
        Info = Info with { Item = "Majik-Gaming/majik#5680" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith("Fabricate ", StringComparison.Ordinal) || card is null
            || card.Faces.Count > 1 || !LineText.HasOneFace(card)) return null;

        var line = LineText.Bare(text);
        var parts = line.Split(", ");
        var values = new string[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            var prefix = i == 0 ? "Fabricate " : "fabricate ";
            if (!parts[i].StartsWith(prefix, StringComparison.Ordinal)
                || !TryValue(parts[i].AsSpan(prefix.Length), out _)) return null;
            values[i] = parts[i][prefix.Length..];
        }

        if (!TypeLineParser.Parse(card.TypeLine).Types.Any(type => type is
                CardType.Artifact or CardType.Battle or CardType.Creature or CardType.Enchantment or CardType.Land or CardType.Planeswalker))
            return null;
        if (PrintedLines.Of(card).Any(printed => printed.Text == line)
            && LineText.UnconditionalParagraph(card, line) is null) return null;

        return new LineReading(Name, string.Join(';', values));
    }

    protected override string? PrintLine(LineReading reading) =>
        Values(reading) is { } values
            ? string.Join(", ", values.Select((value, i) =>
                (i == 0 ? "Fabricate " : "fabricate ") + value.ToString(CultureInfo.InvariantCulture)))
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Values(reading) is { } values
            ? new Seq<AbilityDef>(values.Select(value => (AbilityDef)new AbilityDef.Keyword(Fabricate.Keyword) { Value = value }))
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

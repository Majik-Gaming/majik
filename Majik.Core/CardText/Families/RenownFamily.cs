using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// Reads standalone Renown with a fixed positive value on a single-face creature (#6452, CR 702.112).
/// Grants and paragraphs that refer to the designation have their own rules.
/// </summary>
public sealed class RenownFamily : WholeLineFamily
{
    private const string Prefix = Renown.Keyword + " ";

    public RenownFamily() : base("renown", "CR 702.112a", "CR 702.112b", "CR 702.112c", "CR 207.2") =>
        Info = Info with { Item = "Majik-Gaming/majik#6452" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || card is null
            || card.Faces.Count > 1 || !LineText.HasOneFace(card)) return null;

        var line = LineText.Bare(text);
        if (!line.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        var parameter = line[Prefix.Length..];
        if (!TryValue(parameter, out _) || !TypeLineParser.Parse(card.TypeLine).Types.Contains(CardType.Creature))
            return null;
        if (LineText.UnconditionalParagraph(card, line) is null) return null;

        return new LineReading(Name, parameter);
    }

    protected override string? PrintLine(LineReading reading) =>
        Value(reading) is not null ? Prefix + reading.Parameters : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Value(reading) is { } value
            ? new Seq<AbilityDef>([new AbilityDef.Keyword(Renown.Keyword) { Value = value }])
            : null;

    private static int? Value(LineReading reading) =>
        reading.Self is null && reading.Rest is null && TryValue(reading.Parameters, out var value) ? value : null;

    private static bool TryValue(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
        && value > 0 && text == value.ToString(CultureInfo.InvariantCulture);
}

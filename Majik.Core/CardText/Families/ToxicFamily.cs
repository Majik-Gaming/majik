using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// Standalone "Toxic N" on a single-face creature (CR 702.164a). The citation carries the number.
/// Also writes the definition call of every numbered keyword read from its markers.
/// </summary>
/// <remarks>
/// A line with another keyword, a grant, a token's text, "Toxic X" and a scoped line are not read. Each instance is its
/// own ability and the numbers add up (CR 702.164b); the poison is a result of combat damage to a player (CR 702.164c).
/// </remarks>
public sealed class ToxicFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string Keyword = "Toxic";

    public ToxicFamily() : base("toxic", "CR 702.164a", "CR 702.164b", "CR 702.164c", "CR 207.2") =>
        Info = Info with { Item = "Majik-Gaming/majik#4891" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var line = LineText.Bare(text);
        return line.StartsWith(Keyword + " ", StringComparison.Ordinal)
            && TryValue(line.AsSpan(Keyword.Length + 1), out _)
            && card is { Faces.Count: 0 }
            && LineText.HasOneFace(card) && LineText.IsA(card, "Creature")
            && LineText.UnconditionalParagraph(card, line) is not null
            ? new LineReading(Name, line[(Keyword.Length + 1)..])
            : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: null, Rest: null } && TryValue(reading.Parameters, out _)
            ? $"{Keyword} {reading.Parameters}"
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && PrintLine(reading) is not null && TryValue(reading.Parameters, out var value)
            ? Seq.Of<AbilityDef>(new AbilityDef.Keyword(Keyword) { Value = value })
            : null;

    // The one writer of a numbered marker: a later numbered keyword is read by its own family and written here.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is AbilityDef.Keyword { Value: > 0 and int value } keyword && KeywordMarkers.IsNumbered(keyword.Name)
            ? new AbilitySourceCall($"WithKeyword({DefinitionLiterals.Literal(keyword.Name)}, {DefinitionLiterals.Number(value)})")
            : null;

    private static bool TryValue(ReadOnlySpan<char> text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
        && value > 0 && text.SequenceEqual(value.ToString(CultureInfo.InvariantCulture));
}

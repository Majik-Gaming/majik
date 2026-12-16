using System.Globalization;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A whole line of fixed Bushido instances on a single-face creature (CR 702.45a).
/// Each instance triggers separately (CR 702.45b), so the citation keeps the values in printed order.
/// </summary>
/// <remarks>
/// Reads fixed printed Bushido on one-face creatures and keeps repeated instances in order (#5993). A generated definition
/// writes each instance as <c>WithKeyword(name, value)</c>, for the fixed values the keyword trigger registry supports. Every
/// other line of a card that has this one still needs its own proof.
/// </remarks>
public sealed class BushidoKeywordFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string One = "1";
    public const string GreaterThanOne = ">1";

    public BushidoKeywordFamily() : base("bushido", "CR 702.45a", "CR 702.45b", "CR 207.2") => Info = Info with
    {
        Item = "Majik-Gaming/majik#5993",
        Form = ProofForm.Scenarios,
        Partitions = [One, GreaterThanOne],
    };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (!text.Contains(Bushido.Keyword, StringComparison.Ordinal) || card is null
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")) return null;

        var line = LineText.Bare(text);
        var parts = line.Split(", ");
        var values = new string[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            var prefix = i == 0 ? "Bushido " : "bushido ";
            if (!parts[i].StartsWith(prefix, StringComparison.Ordinal) || !TryValue(parts[i].AsSpan(prefix.Length), out _))
                return null;
            values[i] = parts[i][prefix.Length..];
        }

        // A level band can print a bare keyword that only applies in that band (CR 711.2).
        if (PrintedLines.Of(card).Any(printed => printed.Text == line
                && (printed.Section.Kind != SectionKind.None || printed.Face is not null))) return null;

        return new LineReading(Name, string.Join(';', values));
    }

    protected override string? PrintLine(LineReading reading) =>
        Values(reading) is { } values
            ? string.Join(", ", values.Select((value, i) =>
                (i == 0 ? "Bushido " : "bushido ") + value.ToString(CultureInfo.InvariantCulture)))
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Values(reading) is { } values
            ? new Seq<AbilityDef>(values.Select(value => (AbilityDef)new AbilityDef.Keyword(Bushido.Keyword) { Value = value }))
            : null;

    // A fixed keyword value uses the same builder call for triggered and static abilities.
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is AbilityDef.Keyword { Value: >= 0 and int value } keyword && SupportsFixedKeywordValue(keyword.Name, value)
            ? new AbilitySourceCall($"WithKeyword({DefinitionLiterals.Literal(keyword.Name)}, {DefinitionLiterals.Number(value)})")
            : null;

    private static bool SupportsFixedKeywordValue(string name, int value) =>
        KeywordTriggers.RequiresValue(name) || BloodthirstReplacement.IsKeyword(name)
        || value > 0 && KeywordMarkers.IsNumbered(name);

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

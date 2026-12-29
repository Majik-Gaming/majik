using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>Fixed combat keyword instances in printed order, outside level bands (CR 711.2).</summary>
internal static class NumberedCombatKeywordLine
{
    internal static LineReading? Read(string name, string keyword, string text, CardEntity? card)
    {
        if (!text.Contains(keyword, StringComparison.Ordinal) || card is null
            || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")) return null;

        var line = LineText.Bare(text);
        var parts = line.Split(", ");
        var values = new string[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            var prefix = Prefix(keyword, i);
            if (!parts[i].StartsWith(prefix, StringComparison.Ordinal) || !TryValue(parts[i].AsSpan(prefix.Length), out _))
                return null;
            values[i] = parts[i][prefix.Length..];
        }

        if (PrintedLines.Of(card).Any(printed => printed.Text == line
                && (printed.Section.Kind != SectionKind.None || printed.Face is not null))) return null;

        return new LineReading(name, string.Join(';', values));
    }

    internal static string? Print(LineReading reading, string keyword) =>
        Values(reading) is { } values
            ? string.Join(", ", values.Select((value, i) => Prefix(keyword, i) + value.ToString(CultureInfo.InvariantCulture)))
            : null;

    internal static Seq<AbilityDef>? Define(LineReading reading, string family, string keyword) =>
        reading.Family == family && Values(reading) is { } values
            ? new Seq<AbilityDef>(values.Select(value => (AbilityDef)new AbilityDef.Keyword(keyword) { Value = value }))
            : null;

    private static string Prefix(string keyword, int index) => (index == 0 ? keyword : keyword.ToLowerInvariant()) + " ";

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

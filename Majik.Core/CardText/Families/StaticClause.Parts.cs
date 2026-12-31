using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    // A zero has no sign in the layers, but its spelling belongs to the citation.
    internal readonly record struct Change(int Power, int Toughness, bool NegativePowerZero, bool NegativeToughnessZero)
    {
        internal static Change? Read(string power, string toughness) =>
            ParseNumber(power) is { } p && ParseNumber(toughness) is { } t
                ? new(p, t, power == "-0", toughness == "-0") : null;

        private static int? ParseNumber(string text) =>
            text.Length >= 2 && text[0] is '+' or '-'
            && int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n)
            && (StaticBonusFamily.Signed(n) == text || text == "-0") ? n : null;

        internal (int Power, int Toughness) Values => (Power, Toughness);
        internal LayerPart.PtModify LayerPart() => new(PtFormula.Of(Power, Toughness));
        public override string ToString() =>
            $"{(NegativePowerZero ? "-0" : StaticBonusFamily.Signed(Power))}/{(NegativeToughnessZero ? "-0" : StaticBonusFamily.Signed(Toughness))}";
    }

    internal static Change? ReadChange(Match match) => match.Success
        ? Change.Read(match.Groups["power"].Value, match.Groups["toughness"].Value) : null;

    internal static ImmutableArray<string> Keywords(string text) => text.Length == 0 ? [] : [.. text.Split('|')];

    internal static string? PrintBonus(string? change, ImmutableArray<string> keywords, string? quote = null,
        bool plural = false, bool additional = false, string? secondQuote = null)
    {
        var values = quote is null ? keywords : keywords.Add($"\"{quote}\"");
        // In a list the comma before the last quote can appear inside the preceding quote.
        var gives = values.IsEmpty ? null : (plural ? "have " : "has ") + (secondQuote is null
            ? StaticBonusFamily.List(values) : string.Join(", ", values) + $" and \"{secondQuote}\"");
        if (change is null) return gives;
        var modifies = (plural ? "get " : "gets ") + (additional ? "an additional " : "") + change;
        return gives is null ? modifies : $"{modifies} and {gives}";
    }
}

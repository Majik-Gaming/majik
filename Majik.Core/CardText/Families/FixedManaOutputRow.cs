using System.Text.RegularExpressions;

namespace Majik.Core.CardText.Families;

/// <summary>Fixed mana in one activation, as a bundle or a choice of outputs (CR 106.1, 605.1a).</summary>
internal static class FixedManaOutputRow
{
    internal const string AnyColor = "any color";
    internal const string AnyColorWords = "one mana of any color";
    internal const string Symbol = @"\{[WUBRGC]\}";
    internal const string Shape = @"(?<fixed>(?:" + Symbol + @")+)"
        + @"|(?<list>" + Symbol + @" or " + Symbol + @"|" + Symbol + @"(?:, " + Symbol + @"){1,3}, or " + Symbol + @")"
        + @"|(?<any>" + AnyColorWords + ")";

    private static readonly Regex Printed = new("^(?:" + Shape + @")\z", RegexOptions.CultureInvariant);
    private static readonly Regex Fixed = new(@"^[WUBRGC]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex Choices = new(@"^[WUBRGC](?: or [WUBRGC]){1,4}\z", RegexOptions.CultureInvariant);

    internal static bool IsBundle(string parameters) => Fixed.IsMatch(parameters);
    internal static bool IsChoice(string parameters) => Choices.IsMatch(parameters);
    internal static string? Read(string text) => From(Printed.Match(text));

    internal static string? From(Match match)
    {
        if (!match.Success) return null;
        if (match.Groups["any"].Success) return AnyColor;
        if (match.Groups["fixed"].Success) return LineText.Letters(match.Groups["fixed"].Value);
        var options = Regex.Matches(match.Groups["list"].Value, Symbol).Select(g => LineText.Letters(g.Value)).ToArray();
        return IsListedChoice(options) ? string.Join(" or ", options) : null;
    }

    internal static string? Print(string parameters)
    {
        if (parameters == AnyColor) return AnyColorWords;
        if (IsBundle(parameters)) return LineText.Symbols(parameters);
        if (!IsChoice(parameters)) return null;
        var options = parameters.Split(" or ");
        if (!IsListedChoice(options)) return null;
        var symbols = options.Select(LineText.Symbols).ToArray();
        return symbols.Length == 2 ? $"{symbols[0]} or {symbols[1]}" : $"{string.Join(", ", symbols[..^1])}, or {symbols[^1]}";
    }

    internal static IReadOnlyList<string> Options(string parameters) => parameters == AnyColor ? TapForManaFamily.AnyColor
        : IsChoice(parameters) ? parameters.Split(" or ") : IsBundle(parameters) ? [parameters] : [];

    private static bool IsListedChoice(string[] options) =>
        options.Distinct().Count() == options.Length && !options.SequenceEqual(TapForManaFamily.AnyColor);
}

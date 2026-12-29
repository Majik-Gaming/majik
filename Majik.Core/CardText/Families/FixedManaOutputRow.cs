using System.Text.RegularExpressions;

namespace Majik.Core.CardText.Families;

/// <summary>Fixed mana in one activation, as a bundle or a choice of outputs (CR 106.1, 605.1a).</summary>
internal static class FixedManaOutputRow
{
    internal const string AnyColor = "any color";
    internal const string AnyColorWords = "one mana of any color";
    internal const string Symbol = @"\{[WUBRGC]\}";
    private const string OneColor = " of any one color";
    private static readonly string[] AmountWords = ["two", "three", "four", "five", "six", "seven", "eight", "nine"];
    internal const string Shape = @"(?<fixed>(?:" + Symbol + @")+)"
        + @"|(?<list>" + Symbol + @" or " + Symbol + @"|" + Symbol + @"(?:, " + Symbol + @"){1,3}, or " + Symbol + @")"
        + @"|(?<any>" + AnyColorWords + ")"
        + @"|(?<amount>two|three|four|five|six|seven|eight|nine) mana" + OneColor;

    private static readonly Regex Printed = new("^(?:" + Shape + @")\z", RegexOptions.CultureInvariant);
    private static readonly Regex Fixed = new(@"^[WUBRGC]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex Choices = new(@"^[WUBRGC](?: or [WUBRGC]){1,4}\z", RegexOptions.CultureInvariant);
    private static readonly Regex AnyOne = new(@"^(?<n>[2-9])" + OneColor + @"\z", RegexOptions.CultureInvariant);

    internal static bool IsBundle(string parameters) => Fixed.IsMatch(parameters);
    internal static bool IsChoice(string parameters) => Choices.IsMatch(parameters);
    internal static bool IsAnyOneColor(string parameters) => AnyOne.IsMatch(parameters);
    internal static string? Read(string text) => From(Printed.Match(text));

    internal static string? From(Match match)
    {
        if (!match.Success) return null;
        if (match.Groups["amount"].Success) return $"{Array.IndexOf(AmountWords, match.Groups["amount"].Value) + 2}{OneColor}";
        if (match.Groups["any"].Success) return AnyColor;
        if (match.Groups["fixed"].Success) return LineText.Letters(match.Groups["fixed"].Value);
        var options = Regex.Matches(match.Groups["list"].Value, Symbol).Select(g => LineText.Letters(g.Value)).ToArray();
        return IsListedChoice(options) ? string.Join(" or ", options) : null;
    }

    internal static string? Print(string parameters)
    {
        if (parameters == AnyColor) return AnyColorWords;
        if (AnyOne.Match(parameters) is { Success: true } any) return $"{AmountWords[Amount(any) - 2]} mana{OneColor}";
        if (IsBundle(parameters)) return LineText.Symbols(parameters);
        if (!IsChoice(parameters)) return null;
        var options = parameters.Split(" or ");
        if (!IsListedChoice(options)) return null;
        var symbols = options.Select(LineText.Symbols).ToArray();
        return symbols.Length == 2 ? $"{symbols[0]} or {symbols[1]}" : $"{string.Join(", ", symbols[..^1])}, or {symbols[^1]}";
    }

    internal static IReadOnlyList<string> Options(string parameters) => parameters == AnyColor ? TapForManaFamily.AnyColor
        : AnyOne.Match(parameters) is { Success: true } any ? [.. ColorsOfAmount(Amount(any))]
        : IsChoice(parameters) ? parameters.Split(" or ") : IsBundle(parameters) ? [parameters] : [];

    internal static string ParametersOf(IReadOnlyList<string> options)
    {
        if (options.SequenceEqual(TapForManaFamily.AnyColor)) return AnyColor;
        var amount = options.Count == TapForManaFamily.AnyColor.Count ? options[0].Length : 0;
        return amount is >= 2 and <= 9 && options.SequenceEqual(ColorsOfAmount(amount)) ? $"{amount}{OneColor}" : string.Join(" or ", options);
    }

    private static int Amount(Match any) => any.Groups["n"].Value[0] - '0';

    private static IEnumerable<string> ColorsOfAmount(int amount) => TapForManaFamily.AnyColor.Select(c => new string(c[0], amount));

    private static bool IsListedChoice(string[] options) =>
        options.Distinct().Count() == options.Length && !options.SequenceEqual(TapForManaFamily.AnyColor);
}

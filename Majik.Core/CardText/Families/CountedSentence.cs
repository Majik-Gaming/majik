using System.Text.RegularExpressions;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// Where a sentence says a counted amount (CR 608.2h): "draw a card for each [noun]", "draw cards equal to [amount]", "you
/// gain 2 life for each [noun]", "each opponent loses life equal to [amount]". One reader for every effect of cards or
/// life: it cuts the sentence into the instruction's head and the words of the amount, which are
/// <see cref="CountQuantityFamily"/>'s, and joins them back.
/// </summary>
internal static partial class CountedSentence
{
    internal const string ForEach = " for each ";
    internal const string EqualTo = " equal to ";
    private const string Draw = "draw";

    [GeneratedRegex(@"^(?<head>.+?) (?<n>[1-9][0-9]?) life for each (?<noun>.+)$")]
    private static partial Regex LifeForEach();

    [GeneratedRegex(@"^(?<head>.+?) life equal to (?<amount>the number of .+)$")]
    private static partial Regex LifeEqualTo();

    [GeneratedRegex(@"^draw (?<n>a|two|three|four|five) card(?<s>s?) for each (?<noun>.+)$")]
    private static partial Regex CardsForEach();

    [GeneratedRegex(@"^draw cards equal to (?<amount>the number of .+)$")]
    private static partial Regex CardsEqualTo();

    /// <summary>The head and the counted amount of "[head] N life for each ..." or "[head] life equal to ...", or null.</summary>
    internal static (string Head, QuantityDef Amount)? Life(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (LifeForEach().Match(text) is { Success: true } each)
            return Amount(phrase, grammar, each.Groups["n"].Value + ForEach + each.Groups["noun"].Value) is { } scaled
                ? (each.Groups["head"].Value, scaled) : null;
        return LifeEqualTo().Match(text) is { Success: true } equal
            && Amount(phrase, grammar, equal.Groups["amount"].Value) is { } counted
                ? (equal.Groups["head"].Value, counted) : null;
    }

    /// <summary>The counted number of cards of "draw ...", or null.</summary>
    internal static QuantityDef? Cards(Phrase phrase, IGrammar grammar)
    {
        if (CardsForEach().Match(phrase.Text) is { Success: true } each)
        {
            var n = each.Groups["n"].Value;
            var count = n == "a" ? 1 : LineText.NumberOf(n);
            return (count == 1) == (each.Groups["s"].Length == 0)
                ? Amount(phrase, grammar, count + ForEach + each.Groups["noun"].Value) : null;
        }

        return CardsEqualTo().Match(phrase.Text) is { Success: true } equal
            ? Amount(phrase, grammar, equal.Groups["amount"].Value) : null;
    }

    private static QuantityDef? Amount(Phrase phrase, IGrammar grammar, string words) =>
        grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = words });

    /// <summary>The sentence of <paramref name="head"/> and a counted amount of life.</summary>
    internal static string PrintLife(string head, QuantityDef amount, IRenderer renderer)
    {
        var words = renderer.Render(NodeKind.Quantity, amount);
        if (amount is not QuantityDef.Scaled scaled) return $"{head} life{EqualTo}{words}";
        var at = words.IndexOf(ForEach, StringComparison.Ordinal);
        return $"{head} {words[..at]} life{words[at..]}";
    }

    /// <summary>The sentence of a counted draw.</summary>
    internal static string PrintCards(QuantityDef amount, IRenderer renderer)
    {
        var words = renderer.Render(NodeKind.Quantity, amount);
        if (amount is not QuantityDef.Scaled scaled) return $"{Draw} cards{EqualTo}{words}";
        var at = words.IndexOf(ForEach, StringComparison.Ordinal);
        var cards = scaled.Multiplier == 1 ? "a card"
            : LineText.NumberWord(scaled.Multiplier) is { } word && scaled.Multiplier <= 5 ? $"{word} cards"
            : throw new InvalidOperationException($"A draw of {scaled.Multiplier} cards for each has no words.");
        return $"{Draw} {cards}{words[at..]}";
    }
}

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
    private static readonly QuantityDef.InView CurrentAttackers = new(CountNoun.CurrentAttackers);

    [GeneratedRegex(@"^(?<head>.+?) (?<n>[1-9][0-9]?) life for each (?<noun>.+)$")]
    private static partial Regex LifeForEach();

    [GeneratedRegex(@"^(?<head>.+?) life equal to (?<amount>.+)$")]
    private static partial Regex LifeEqualTo();

    [GeneratedRegex(@"^(?<n>a|two|three|four|five) card(?<s>s?) for each (?<noun>.+)$")]
    private static partial Regex CardsForEach();

    [GeneratedRegex(@"^draw cards equal to (?<amount>.+)$")]
    private static partial Regex CardsEqualTo();

    /// <summary>The head and the counted amount of "[head] N life for each ..." or "[head] life equal to ...", or null.</summary>
    internal static (string Head, QuantityDef Amount)? Life(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text.Contains(" life for each ", StringComparison.Ordinal)
            && LifeForEach().Match(text) is { Success: true } each)
        {
            var number = each.Groups["n"].Value;
            var noun = each.Groups["noun"].Value;
            var scaled = noun == "attacking creature"
                ? new QuantityDef.Scaled(CurrentAttackers, CountQuantityFamily.Printing(number)!.Value)
                : Amount(phrase, grammar, number + ForEach + noun);
            return scaled is null ? null : (each.Groups["head"].Value, scaled);
        }
        if (!text.Contains(" life equal to ", StringComparison.Ordinal)
            || LifeEqualTo().Match(text) is not { Success: true } equal) return null;
        var words = equal.Groups["amount"].Value;
        var head = equal.Groups["head"].Value;
        var counted = words switch
        {
            "the number of attacking creatures" => CurrentAttackers,
            QuantityDef.TurnCount.RecipientsLifeLostWords when head == "each opponent loses" =>
                new QuantityDef.TurnCount(QuantityDef.TurnFact.RecipientsLifeLost),
            _ => InstructionResultWords.Read(head, words, phrase.PreviousInstruction) ?? EqualAmount(phrase, grammar, words),
        };
        return counted is not null && IsAmount(counted)
            ? (equal.Groups["head"].Value, counted) : null;
    }

    /// <summary>The counted number of cards of "draw ...", or null.</summary>
    internal static QuantityDef? Cards(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith("draw ", StringComparison.Ordinal)) return null;
        return CardsForEach(phrase with { Text = phrase.Text[5..] }, grammar)
            ?? (CardsEqualTo().Match(phrase.Text) is { Success: true } equal
                && EqualAmount(phrase, grammar, equal.Groups["amount"].Value) is { } amount
                && IsAmount(amount) ? amount : null);
    }

    internal static QuantityDef? CardsForEach(Phrase phrase, IGrammar grammar)
    {
        if (CardsForEach().Match(phrase.Text) is { Success: true } each)
        {
            var n = each.Groups["n"].Value;
            var count = n == "a" ? 1 : LineText.NumberOf(n);
            return (count == 1) == (each.Groups["s"].Length == 0)
                ? Amount(phrase, grammar, count + ForEach + each.Groups["noun"].Value) : null;
        }

        return null;
    }

    internal static bool IsAmount(QuantityDef amount) =>
        amount is QuantityDef.PreviousInstructionResult
        || ObjectAmountWords.Print(amount) is not null || CountQuantityFamily.IsCounted(amount);

    private static QuantityDef? EqualAmount(Phrase phrase, IGrammar grammar, string words) =>
        ObjectAmountWords.ReadBound(phrase with { Text = words }) ?? Amount(phrase, grammar, words);

    private static QuantityDef? Amount(Phrase phrase, IGrammar grammar, string words) =>
        grammar.Read<QuantityDef>(NodeKind.Quantity, phrase with { Text = words });

    /// <summary>The sentence of <paramref name="head"/> and a counted amount of life.</summary>
    internal static string PrintLife(string head, QuantityDef amount, IRenderer renderer)
    {
        if (amount is QuantityDef.PreviousInstructionResult result)
            return $"{head} life{EqualTo}{InstructionResultWords.Print(result.Kind)}";
        var words = ObjectAmountWords.Print(amount) ?? renderer.Render(NodeKind.Quantity, amount);
        if (amount is not QuantityDef.Scaled scaled) return $"{head} life{EqualTo}{words}";
        var at = words.IndexOf(ForEach, StringComparison.Ordinal);
        return $"{head} {words[..at]} life{words[at..]}";
    }

    /// <summary>The sentence of a counted draw.</summary>
    internal static string PrintCards(QuantityDef amount, IRenderer renderer)
    {
        var words = ObjectAmountWords.Print(amount) ?? renderer.Render(NodeKind.Quantity, amount);
        if (amount is not QuantityDef.Scaled scaled) return $"{Draw} cards{EqualTo}{words}";
        return $"{Draw} {PrintCardsForEach(scaled, words)}";
    }

    internal static string PrintCardsForEach(QuantityDef.Scaled scaled, string words)
    {
        var at = words.IndexOf(ForEach, StringComparison.Ordinal);
        var cards = scaled.Multiplier == 1 ? "a card"
            : LineText.NumberWord(scaled.Multiplier) is { } word && scaled.Multiplier <= 5 ? $"{word} cards"
            : throw new InvalidOperationException($"An instruction of {scaled.Multiplier} cards for each has no words.");
        return $"{cards}{words[at..]}";
    }
}

using System.Globalization;
using Majik.Core.Definitions;
using Majik.Core.Keywords;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The one spelling of <see cref="EffectDef.ExileTopForPlay"/> (CR 406, 611.2a): a count (one to ten, or the announced
/// X), "you may play" with the cards named as "that card", "it", "those cards" or "them", and the duration in front of or
/// behind that sentence. Both the effect family and the spell family read and print through it.
/// </summary>
internal static class ExileTopForPlayPhrase
{
    private const string Head = "exile the top ";
    private const string VariableHead = Head + "X cards of your library";
    private const string WhereX = ", where X is ";

    private static readonly string[] Words = ["two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    // CR 508.6, 608.2h: this is a count of declarations in the turn's history.
    private static readonly QuantityDef.OpponentsAttackedThisTurn Attacked = new();

    private static readonly string HistoryHead = VariableHead + WhereX + CountQuantityFamily.CountedWords(Attacked) + ". ";

    internal static EffectDef.ExileTopForPlay? ReadAttackHistory(string phrase) =>
        phrase.StartsWith(HistoryHead, StringComparison.Ordinal)
        && Read(VariableHead + ". " + phrase[HistoryHead.Length..]) is { } exile
            ? exile with { Count = Attacked } : null;

    internal static string? PrintAttackHistory(EffectDef.ExileTopForPlay node) =>
        node.Count == Attacked && Print(node with { Count = QuantityDef.AnnouncedX }) is { } phrase
            ? HistoryHead + phrase[(VariableHead.Length + 2)..] : null;

    internal static EffectDef.ExileTopForPlay? Read(string phrase)
    {
        if (!phrase.StartsWith(Head, StringComparison.Ordinal)) return null;
        if (CountOf(phrase) is not { } count) return null;
        foreach (var expiry in Enum.GetValues<ExilePlayExpiry>())
        foreach (var elsewhere in (bool[])[false, true])
        foreach (var pronoun in (bool[])[false, true])
        {
            var node = new EffectDef.ExileTopForPlay(count) { Expiry = expiry, Words = new(pronoun, elsewhere) };
            if (Print(node) == phrase) return node;
        }
        return null;
    }

    internal static EffectDef.ExileTopForPlay? ReadChoice(string phrase)
    {
        if (!phrase.StartsWith(Head, StringComparison.Ordinal) || CountOf(phrase) is not QuantityDef.Fixed { Value: > 1 } count)
            return null;
        var effect = new EffectDef.ExileTopForPlay(count) { ChooseOne = true };
        return PrintChoice(effect) == phrase ? effect : null;
    }

    internal static string? PrintChoice(EffectDef.ExileTopForPlay effect) =>
        effect is { ChooseOne: true, Count: QuantityDef.Fixed { Value: >= 2 and <= 10 } count,
            Expiry: ExilePlayExpiry.EndOfTurn, Words: { Pronoun: false, DurationElsewhere: false }, StillExiled: null }
            ? $"{Head}{Words[count.Value - 2]} cards of your library, then choose one of them. You may play that card this turn"
            : null;

    private static QuantityDef? CountOf(string phrase)
    {
        var rest = phrase.AsSpan(Head.Length);
        if (rest.StartsWith("card ", StringComparison.Ordinal)) return QuantityDef.Of(1);
        var end = rest.IndexOf(' ');
        if (end < 0) return null;
        var word = rest[..end].ToString();
        if (word == "X") return QuantityDef.AnnouncedX;
        var index = Array.IndexOf(Words, word);
        return index < 0 ? null : QuantityDef.Of(index + 2);
    }

    /// <summary>The phrase of a node, or null for a count this does not spell or a node with a later sentence about the
    /// cards, which its frame writes.</summary>
    internal static string? Print(EffectDef.ExileTopForPlay node)
    {
        if (node.StillExiled is not null || node.ChooseOne) return null;
        var one = node.Count is QuantityDef.Fixed { Value: 1 };
        var number = node.Count is QuantityDef.Fixed { Value: var n } ? n : 0;
        var cards = one ? "card"
            : number >= 2 && number - 2 < Words.Length ? Words[number - 2] + " cards"
            : node.Count == QuantityDef.AnnouncedX ? "X cards"
            : null;
        if (cards is null) return null;
        var played = node.Words.Pronoun ? one ? "it" : "them" : one ? "that card" : "those cards";
        var start = Head + cards + " of your library. ";
        // "This turn" follows the sentence and the longer durations lead it, unless the card prints it the other way.
        return (node.Expiry, node.Words.DurationElsewhere) switch
        {
            (ExilePlayExpiry.EndOfTurn, false) => $"{start}You may play {played} this turn",
            (ExilePlayExpiry.EndOfTurn, true) => $"{start}Until end of turn, you may play {played}",
            (ExilePlayExpiry.EndOfYourNextTurn, false) => $"{start}Until the end of your next turn, you may play {played}",
            (ExilePlayExpiry.EndOfYourNextTurn, true) => $"{start}You may play {played} until the end of your next turn",
            (ExilePlayExpiry.UntilYourNextEndStep, false) => $"{start}Until your next end step, you may play {played}",
            (ExilePlayExpiry.UntilYourNextEndStep, true) => $"{start}You may play {played} until your next end step",
            _ => null,
        };
    }

    /// <summary>The count as a citation writes it: "1" to "10", or "X".</summary>
    internal static string CountText(QuantityDef count) => count is QuantityDef.Fixed { Value: var n }
        ? n.ToString(CultureInfo.InvariantCulture)
        : "X";
}

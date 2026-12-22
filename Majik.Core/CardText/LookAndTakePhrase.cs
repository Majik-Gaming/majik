using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.CardText;

/// <summary>The effect "look at the top N cards of your library. You may reveal a &lt;kind&gt; card from among them and
/// put it into your hand. Put the rest on the bottom of your library in a random order" (CR 401.4, 701.20), apart from
/// the ability it stands in, so that any frame can read it. The sentence carries no final period. A kind is a card type,
/// a subtype, or two of those joined by "or"; "Dragon card" is the subtype alone (CR 205.3).</summary>
internal static class LookAndTakePhrase
{
    private const string Start = "Look at the top ";
    private const string Middle = " cards of your library. You may reveal ";
    private const string End = " card from among them and put it into your hand. "
        + "Put the rest on the bottom of your library in a random order";

    private static readonly string[] Numbers = ["two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    /// <summary>The effect of <paramref name="text"/>, or null when it is not wholly this instruction.</summary>
    internal static EffectDef.LookAndTakeToHand? Read(string text)
    {
        if (!text.StartsWith(Start, StringComparison.Ordinal) || !text.EndsWith(End, StringComparison.Ordinal)) return null;
        var middle = text.IndexOf(Middle, Start.Length, StringComparison.Ordinal);
        if (middle < 0 || middle + Middle.Length >= text.Length - End.Length) return null;
        var number = Array.IndexOf(Numbers, text[Start.Length..middle]);
        var kind = text[(middle + Middle.Length)..^End.Length];
        var space = kind.IndexOf(' ');
        if (number < 0 || space < 0 || Effect(number + 2, kind[(space + 1)..]) is not { } effect) return null;
        return Print(effect) == text ? effect : null;
    }

    /// <summary>The effect that looks at <paramref name="count"/> cards for a kind printed as <paramref name="words"/>,
    /// or null when this phrase does not write it.</summary>
    internal static EffectDef.LookAndTakeToHand? Effect(int count, string words) =>
        Filter(words) is { } what && new EffectDef.LookAndTakeToHand(count, what) is var effect && Print(effect) is not null
        && Words(what) == words ? effect : null;

    /// <summary>The sentence of <paramref name="effect"/>, or null when this phrase does not write it.</summary>
    internal static string? Print(EffectDef.LookAndTakeToHand effect)
    {
        if (effect.Count < 2 || effect.Count - 2 >= Numbers.Length || !Supported(effect.What)) return null;
        return $"{Start}{Numbers[effect.Count - 2]}{Middle}{Kind(effect.What)}{End}";
    }

    /// <summary>The words of a kind, as the card prints them ("Dragon", "creature or land").</summary>
    internal static string Words(CostSpellFilter filter) => CostModifierFamily.Print(filter);

    /// <summary>The kind with its article ("a Dragon", "an artifact").</summary>
    internal static string Kind(CostSpellFilter filter) => $"{LineText.Article(Words(filter))} {Words(filter)}";

    private static CostSpellFilter? Filter(string words) =>
        CostModifierFamily.ReadFilterWords(words, eachSpell: false) is { } filter && Supported(filter) ? filter : null;

    // A color, a negation or two words about one card are other wordings, not read yet.
    private static bool Supported(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Type or CostSpellFilter.Subtype => true,
        CostSpellFilter.Either { UsesAnd: false } either =>
            either.Left is CostSpellFilter.Type or CostSpellFilter.Subtype && Supported(either.Right),
        _ => false,
    };
}

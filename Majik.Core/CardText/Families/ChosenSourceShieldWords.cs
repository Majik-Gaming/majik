using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>The words shared by spells and activations that choose a damage source (CR 609.7a, 615.5, 615.8).</summary>
internal static class ChosenSourceShieldWords
{
    internal const string Opening = "The next time ";
    internal const string Close = " would deal damage to you this turn, prevent that damage";
    private const string Choice = "source of your choice";
    private const string ChosenColor = Choice + " of the chosen color";
    private const string Gain = ". You gain life equal to the damage prevented this way";
    private const string Return = ". If damage is prevented this way, ";
    private const string Damage = " deals that much damage to that source's controller";

    internal static bool Candidate(ReadOnlySpan<char> text) =>
        text.StartsWith(Opening, StringComparison.OrdinalIgnoreCase) && text.Contains(Close, StringComparison.Ordinal);

    internal static EffectDef.PreventNextFromChosenSource? Read(Phrase phrase)
    {
        var text = phrase.Text;
        if (!Candidate(text)) return null;
        var end = text.IndexOf(Close, StringComparison.Ordinal);
        if (end < Opening.Length) return null;
        var noun = text.AsSpan(Opening.Length, end - Opening.Length);
        var quality = ReadChoice(noun);
        if (quality is null && !noun.SequenceEqual("a " + Choice)) return null;

        var rider = text[(end + Close.Length)..];
        if (rider.Length == 0) return new(PreventedThen.Nothing, quality);
        if (rider == Gain) return new(PreventedThen.GainLife, quality);
        if (rider.StartsWith(Return, StringComparison.Ordinal) && rider.EndsWith(Damage, StringComparison.Ordinal)
            && rider.Length > Return.Length + Damage.Length && phrase.Card is { } card)
        {
            var named = rider[Return.Length..^Damage.Length];
            if (SelfReference.IsWholeReference(named, card)) return new(PreventedThen.ReturnDamage, quality,
                named.Equals(card.Name, StringComparison.OrdinalIgnoreCase) ? card.Name : named);
        }
        return null;
    }

    private static ObjectFilter? ReadChoice(ReadOnlySpan<char> noun)
    {
        if (noun.SequenceEqual("a " + ChosenColor)) return new ObjectFilter.HasChosenColor();
        if (!noun.EndsWith(" " + Choice, StringComparison.Ordinal)) return null;
        var article = noun.StartsWith("an ", StringComparison.Ordinal) ? 3
            : noun.StartsWith("a ", StringComparison.Ordinal) ? 2 : 0;
        if (article == 0 || noun.Length <= article + Choice.Length + 1) return null;
        var word = noun[article..^(Choice.Length + 1)];
        var either = word.IndexOf(" or ", StringComparison.Ordinal);
        if (either >= 0)
            return ColorOf(word[..either]) is { } first && ColorOf(word[(either + 4)..]) is { } second && first != second
                ? ObjectFilter.Is(first) | ObjectFilter.Is(second) : null;
        if (ColorOf(word) is { } color) return ObjectFilter.Is(color);
        return Enum.TryParse(word, ignoreCase: true, out CardType type) && Enum.IsDefined(type) ? ObjectFilter.Is(type) : null;
    }

    private static ManaColor? ColorOf(ReadOnlySpan<char> words) =>
        Enum.TryParse(words, ignoreCase: true, out ManaColor color) && color is >= ManaColor.White and <= ManaColor.Green
            ? color : null;

    internal static string? Render(EffectDef.PreventNextFromChosenSource effect)
    {
        var noun = effect.Quality switch
        {
            null => Choice,
            ObjectFilter.HasColor color => $"{SliceInfo.Lower(color.Color.ToString())} {Choice}",
            ObjectFilter.Or { A: ObjectFilter.HasColor a, B: ObjectFilter.HasColor b } =>
                $"{SliceInfo.Lower(a.Color.ToString())} or {SliceInfo.Lower(b.Color.ToString())} {Choice}",
            ObjectFilter.HasCardType type => $"{SliceInfo.Lower(type.Type.ToString())} {Choice}",
            ObjectFilter.HasChosenColor => ChosenColor,
            _ => null,
        };
        if (noun is null) return null;
        var lead = SliceInfo.Lower(Opening) + LineText.Article(noun) + " " + noun + Close;
        return effect.Then switch
        {
            PreventedThen.Nothing => lead,
            PreventedThen.GainLife => lead + Gain,
            PreventedThen.ReturnDamage when effect.PrintedReference is { } name => lead + Return + name + Damage,
            _ => null,
        };
    }
}

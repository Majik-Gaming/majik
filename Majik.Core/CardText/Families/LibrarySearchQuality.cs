using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>The type, subtype, color and supertype of a card searched for in the library (CR 205, 701.23b).</summary>
internal static class LibrarySearchQuality
{
    internal static ObjectFilter? Read(string words, bool allowAlternatives = false)
    {
        var either = allowAlternatives ? words.IndexOf(" or ", StringComparison.Ordinal) : -1;
        if (either > 0 && Noun(words[..either]) is { } left
            && Noun(words[(either + " or ".Length)..]) is { } right && left != right)
            return left | right;
        var split = words.IndexOf(' ');
        if (split > 0 && Modifier(words[..split]) is { } modifier && Read(words[(split + 1)..]) is { } noun)
            return modifier & noun;
        if (Modifier(words) is { } single) return single;
        if (Noun(words) is { } quality) return quality;
        return split > 0 && Noun(words[..split]) is { } first && Noun(words[(split + 1)..]) is { } second && first != second
            ? first & second : null;
    }

    private static ObjectFilter? Modifier(string word)
    {
        if (word == HistoricNoun.Word) return ObjectFilter.Historic;
        if (word == "nonlegendary") return !ObjectFilter.Is(CardSupertype.Legendary);
        if (word == "nonland") return !ObjectFilter.Is(CardType.Land);
        if (word == "colorless") return TargetPhraseFamily.Colorless;
        if (Enum.TryParse<CardSupertype>(word, true, out var supertype) && supertype is CardSupertype.Legendary or CardSupertype.Snow)
            return ObjectFilter.Is(supertype);
        if (Enum.TryParse<ManaColor>(word, true, out var color) && color is >= ManaColor.White and <= ManaColor.Green)
            return ObjectFilter.Is(color);
        return null;
    }

    private static ObjectFilter? Noun(string word)
    {
        if (word == "permanent") return ObjectFilter.PermanentCard;
        if (CardTypeWords.TryParse(word, out var type) && Enum.IsDefined(type)) return ObjectFilter.Is(type);
        return SubtypeNames.TryParse(word, out var subtype) ? ObjectFilter.Is(subtype) : null;
    }

    internal static string? Words(ObjectFilter filter)
    {
        if (filter == ObjectFilter.PermanentCard) return "permanent";
        return filter switch
        {
            ObjectFilter.HasCardType type => type.Type.ToString().ToLowerInvariant(),
            ObjectFilter.HasCardSubtype subtype => SubtypeNames.Printed(subtype.Subtype),
            ObjectFilter.IsHistoricObject => HistoricNoun.Word,
            ObjectFilter.Not(ObjectFilter.HasCardSupertype { Supertype: CardSupertype.Legendary }) => "nonlegendary",
            ObjectFilter.Not(ObjectFilter.HasCardType { Type: CardType.Land }) => "nonland",
            ObjectFilter.Not when filter == TargetPhraseFamily.Colorless => "colorless",
            ObjectFilter.HasCardSupertype { Supertype: CardSupertype.Legendary or CardSupertype.Snow } type =>
                type.Supertype.ToString().ToLowerInvariant(),
            ObjectFilter.HasColor { Color: >= ManaColor.White and <= ManaColor.Green } color =>
                color.Color.ToString().ToLowerInvariant(),
            ObjectFilter.And(var left, var right) when Words(left) is { } a && Words(right) is { } b => $"{a} {b}",
            ObjectFilter.Or(var left, var right) when IsNoun(left) && IsNoun(right) && left != right =>
                $"{Words(left)} or {Words(right)}",
            _ => null,
        };
    }

    private static bool IsNoun(ObjectFilter filter) => filter is ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype
        || filter == ObjectFilter.PermanentCard;

    // A nonpermanent card cannot enter the battlefield (CR 304.4, 307.4). A creature subtype alone can also occur
    // on a kindred instant or sorcery (CR 308.2); the wording must guarantee that what it finds is a permanent.
    internal static bool GuaranteesPermanent(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType type => CurrentCharacteristics.PermanentCardTypes.Contains(type.Type),
        ObjectFilter.HasCardSubtype subtype => SubtypeClasses.PermanentType(subtype.Subtype) is
            CardType.Artifact or CardType.Enchantment or CardType.Land or CardType.Planeswalker or CardType.Battle,
        ObjectFilter.And(var left, var right) => GuaranteesPermanent(left) || GuaranteesPermanent(right),
        ObjectFilter.Or(var left, var right) => GuaranteesPermanent(left) && GuaranteesPermanent(right),
        _ => filter == ObjectFilter.PermanentCard,
    };
}

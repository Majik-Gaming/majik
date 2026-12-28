using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>Untargeted graveyard groups selected by the current object's arrival (CR 400.7, 404.1).</summary>
internal static class GraveyardArrivalGroup
{
    private static readonly ObjectFilter PermanentCards = OfTypes(CurrentCharacteristics.PermanentCardTypes.ToArray());
    private static readonly CardType[] ListedTypes = [CardType.Artifact, CardType.Creature, CardType.Enchantment, CardType.Land];
    private static readonly ObjectFilter ListedCards = OfTypes(ListedTypes);

    internal static ObjectFilter? Read(string words)
    {
        if (GraveyardArrivalPhrase.Take(ref words, plural: true) is not { } arrived) return null;
        var kind = words switch
        {
            "permanent cards" => PermanentCards,
            "creature cards" => ObjectFilter.Is(CardType.Creature),
            "artifact, creature, enchantment, and land cards" => ListedCards,
            _ => null,
        };
        return kind is null ? null : kind & arrived;
    }

    internal static string? Print(ObjectFilter filter)
    {
        if (filter is not ObjectFilter.And(var kind, var history)
            || GraveyardArrivalPhrase.Print(history, plural: true) is not { } arrived) return null;
        var noun = kind switch
        {
            ObjectFilter.HasCardType(CardType.Creature) => "creature cards",
            _ when kind == PermanentCards => "permanent cards",
            _ when kind == ListedCards => "artifact, creature, enchantment, and land cards",
            _ => null,
        };
        return noun is null ? null : noun + arrived;
    }

    private const string ReturnToHand = "return to your hand all ";
    private const string InYours = " in your graveyard";
    private const string IntoYours = " that were put into your graveyard from the battlefield this turn";

    internal static EffectDef.ReturnFromGraveyard? ReadHand(string text)
    {
        if (!text.StartsWith(ReturnToHand, StringComparison.Ordinal)) return null;
        var group = text[ReturnToHand.Length..];
        var into = group.EndsWith(IntoYours, StringComparison.Ordinal);
        var ending = into ? IntoYours : InYours + GraveyardArrivalPhrase.Plural;
        if (!group.EndsWith(ending, StringComparison.Ordinal)
            || Read(group[..^ending.Length] + GraveyardArrivalPhrase.Plural) is not { } filter) return null;
        return new(new Affected.YourGraveyardCards(filter) { NamesDestinationInArrival = into }, new ReturnTo.Hand());
    }

    internal static string? PrintHand(EffectDef effect)
    {
        if (effect is not EffectDef.ReturnFromGraveyard
            { Who: Affected.YourGraveyardCards { ExceptSacrificed: false } yours, To: ReturnTo.Hand, MayReturn: false }
            || Print(yours.Filter) is not { } phrase) return null;
        var ending = yours.NamesDestinationInArrival ? IntoYours : InYours + GraveyardArrivalPhrase.Plural;
        return ReturnToHand + phrase[..^GraveyardArrivalPhrase.Plural.Length] + ending;
    }

    private static ObjectFilter OfTypes(IEnumerable<CardType> types) =>
        types.Select(type => ObjectFilter.Is(type)).Aggregate((left, right) => left | right);
}

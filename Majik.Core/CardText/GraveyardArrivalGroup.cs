using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText;

/// <summary>Untargeted graveyard groups selected by the current object's arrival (CR 400.7, 404.1).</summary>
internal static class GraveyardArrivalGroup
{
    private static readonly ObjectFilter PermanentCards = OfTypes(CurrentCharacteristics.PermanentCardTypes.ToArray());
    internal static ObjectFilter? ReadNoun(string noun)
    {
        var kind = noun switch
        {
            "cards" => ObjectFilter.Any,
            "permanent cards" => PermanentCards,
            _ => ReadTypes(noun),
        };
        return kind is null ? null : kind & new ObjectFilter.GraveyardArrival(ZoneType.Battlefield);
    }

    internal static string? PrintNoun(ObjectFilter filter)
    {
        if (filter is not ObjectFilter.And(var kind, ObjectFilter.GraveyardArrival(ZoneType.Battlefield))) return null;
        if (kind == ObjectFilter.Any) return "cards";
        if (kind == PermanentCards) return "permanent cards";
        var types = new List<string>();
        return TakeTypes(kind, types) && types.Distinct(StringComparer.Ordinal).Count() == types.Count
            ? PrintTypes(types) : null;
    }

    private static ObjectFilter? ReadTypes(string noun)
    {
        const string cards = " cards";
        if (!noun.EndsWith(cards, StringComparison.Ordinal)) return null;
        var names = noun[..^cards.Length].Replace(", and ", ", ", StringComparison.Ordinal)
            .Replace(" and ", ", ", StringComparison.Ordinal).Split(", ", StringSplitOptions.None);
        if (PrintTypes(names) != noun || names.Distinct(StringComparer.Ordinal).Count() != names.Length) return null;
        var types = new List<CardType>(names.Length);
        foreach (var name in names)
        {
            if (!Enum.TryParse<CardType>(name, ignoreCase: true, out var type)
                || !Enum.IsDefined(type) || type.ToString().ToLowerInvariant() != name) return null;
            types.Add(type);
        }
        return OfTypes(types);
    }

    private static bool TakeTypes(ObjectFilter filter, List<string> names)
    {
        if (filter is ObjectFilter.Or(var left, ObjectFilter.HasCardType(var right)))
        {
            if (!TakeTypes(left, names)) return false;
            names.Add(right.ToString().ToLowerInvariant());
            return true;
        }
        if (filter is not ObjectFilter.HasCardType(var type)) return false;
        names.Add(type.ToString().ToLowerInvariant());
        return true;
    }

    private static string PrintTypes(IReadOnlyList<string> names) => names.Count switch
    {
        1 => names[0] + " cards",
        2 => $"{names[0]} and {names[1]} cards",
        _ => $"{string.Join(", ", names.Take(names.Count - 1))}, and {names[^1]} cards",
    };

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
            || ReadNoun(group[..^ending.Length]) is not { } filter) return null;
        return new(new Affected.YourGraveyardCards(filter) { NamesDestinationInArrival = into }, new ReturnTo.Hand());
    }

    internal static string? PrintHand(EffectDef effect)
    {
        if (effect is not EffectDef.ReturnFromGraveyard
            { Who: Affected.YourGraveyardCards { ExceptSacrificed: false } yours, To: ReturnTo.Hand, MayReturn: false }
            || PrintNoun(yours.Filter) is not { } noun) return null;
        var ending = yours.NamesDestinationInArrival ? IntoYours : InYours + GraveyardArrivalPhrase.Plural;
        return ReturnToHand + noun + ending;
    }

    private static ObjectFilter OfTypes(IEnumerable<CardType> types) =>
        types.Select(type => ObjectFilter.Is(type)).Aggregate((left, right) => left | right);
}

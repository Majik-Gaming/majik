using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.23 and 701.24. An entry or attack grants one qualified search across the chosen zones.</summary>
internal sealed class QualifiedSearchRow : TriggerInstructionRow
{
    internal override string Id => "qualified-search";
    internal override bool Records(EffectDef effect) => effect is EffectDef.SearchForLands
        { Zones: QualifiedSearchWords.Both };
    internal override bool Matches(EffectDef effect) => effect is EffectDef.SearchForLands search
        && QualifiedSearchWords.Print(search) is not null;
    internal override bool MayBeOptional(EffectDef effect) => true;
    internal override bool Joins(EffectDef effect) => false;
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        condition is null && trigger is TriggerDef.EntersSelf or TriggerDef.EntersOrAttacksSelf;
}

/// <summary>The words for one qualified search, shared by the effect grammar and the prompt.</summary>
internal static class QualifiedSearchWords
{
    internal const SearchZones Both = SearchZones.Library | SearchZones.Graveyard;
    private const string LibraryFirst = "earch your library and/or graveyard for ";
    private const string GraveyardFirst = "earch your graveyard and/or library for ";
    private const string ConditionalShuffle = ". If you search your library this way, shuffle";
    private const string UnconditionalShuffle = ", then shuffle";
    private const string CardNamedPrefix = "card named ";
    private const string BasicOrNamed = "basic land card or a ";
    private static readonly ObjectFilter BasicLand = LandQuality.Of(true, []);

    internal static EffectDef.SearchForLands? Read(string text)
    {
        if (text.Length == 0 || text[0] is not ('s' or 'S')) return null;
        var body = text.AsSpan(1);
        var reverse = body.StartsWith(GraveyardFirst, StringComparison.Ordinal);
        if (!reverse && !body.StartsWith(LibraryFirst, StringComparison.Ordinal)) return null;
        body = body[(reverse ? GraveyardFirst.Length : LibraryFirst.Length)..];
        var conditional = body.EndsWith(ConditionalShuffle, StringComparison.Ordinal);
        if (!conditional && !body.EndsWith(UnconditionalShuffle, StringComparison.Ordinal)) return null;
        body = body[..^(conditional ? ConditionalShuffle.Length : UnconditionalShuffle.Length)];

        var several = body.StartsWith("up to ", StringComparison.Ordinal);
        var andPut = several ? ", reveal them, and put them into your hand" : ", reveal it, and put it into your hand";
        var thenPut = several ? ", reveal them, then put them into your hand" : ", reveal it, then put it into your hand";
        var saysThen = body.EndsWith(thenPut, StringComparison.Ordinal);
        if (!saysThen && !body.EndsWith(andPut, StringComparison.Ordinal)) return null;
        body = body[..^(saysThen ? thenPut.Length : andPut.Length)];

        var count = 1;
        if (several)
        {
            body = body["up to ".Length..];
            var split = body.IndexOf(' ');
            if (split < 0 || (count = LineText.NumberOf(body[..split].ToString())) < 2
                || body[^1] != 's') return null;
            body = body[(split + 1)..^1];
        }
        else
        {
            var article = body.IndexOf(' ');
            if (article < 0) return null;
            body = body[(article + 1)..];
        }

        if (ReadQuality(body) is not { } finds) return null;
        var search = new EffectDef.SearchForLands(finds, FoundLandsGo.IntoYourHand)
        {
            Count = count, UpTo = several, Zones = Both, ConditionalShuffle = conditional,
            GraveyardFirst = reverse, ThenPutInHand = saysThen,
        };
        return Print(search) is { } roundTrip && roundTrip.AsSpan(1).SequenceEqual(text.AsSpan(1)) ? search : null;
    }

    internal static string? Print(EffectDef.SearchForLands search)
    {
        if (search is not
            {
                Zones: Both, To: FoundLandsGo.IntoYourHand, Reveal: not false, ShareALandType: false,
                UntapFoundIf: null, SaysCard: false,
            } || Quality(search.Finds) is not { } quality) return null;
        var several = search.Count > 1;
        string sought;
        if (search.Count == 1 && !search.UpTo)
            sought = $"{LineText.Article(quality)} {quality}";
        else if (several && search.UpTo && search.Finds is ObjectFilter.HasCardSubtype
            && LineText.NumberWord(search.Count) is { } word)
            sought = $"up to {word} {quality}s";
        else return null;
        var pronoun = several ? "them" : "it";
        return "s" + (search.GraveyardFirst ? GraveyardFirst : LibraryFirst) + sought
            + $", reveal {pronoun}, {(search.ThenPutInHand ? "then" : "and")} put {pronoun} into your hand"
            + (search.ConditionalShuffle ? ConditionalShuffle : UnconditionalShuffle);
    }

    private static ObjectFilter? ReadQuality(ReadOnlySpan<char> words)
    {
        if (words.StartsWith(BasicOrNamed, StringComparison.Ordinal)
            && words[BasicOrNamed.Length..].StartsWith(CardNamedPrefix, StringComparison.Ordinal)
            && ReadName(words[(BasicOrNamed.Length + CardNamedPrefix.Length)..]) is { } alternate)
            return BasicLand | alternate;
        if (words.StartsWith(CardNamedPrefix, StringComparison.Ordinal)) return ReadName(words[CardNamedPrefix.Length..]);
        if (words.SequenceEqual("basic land card")) return BasicLand;
        const string ManaValue = "artifact card with mana value ";
        const string AtMost = " or less";
        if (words.StartsWith(ManaValue, StringComparison.Ordinal) && words.EndsWith(AtMost, StringComparison.Ordinal)
            && int.TryParse(words[ManaValue.Length..^AtMost.Length], out var value) && value >= 0)
            return ObjectFilter.Is(CardType.Artifact) & ObjectFilter.CardManaValueAtMost(value);
        if (words.SequenceEqual("Ally creature card")) return ObjectFilter.Is(CardSubtype.Ally) & ObjectFilter.Is(CardType.Creature);
        const string Card = " card";
        return words.EndsWith(Card, StringComparison.Ordinal)
            && Enum.TryParse<CardSubtype>(words[..^Card.Length], out var subtype) && Enum.IsDefined(subtype)
            ? ObjectFilter.Is(subtype) : null;
    }

    // No card name holds the word "card": such words go on to describe another card ("named X or a card named Y").
    private static ObjectFilter? ReadName(ReadOnlySpan<char> name) =>
        name.IsEmpty || !name.SequenceEqual(name.Trim()) || name.Contains(" card", StringComparison.Ordinal) ? null : ObjectFilter.Named(name.ToString());

    internal static string? Quality(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasName named => CardNamedPrefix + named.Name,
        ObjectFilter.Or(var basic, ObjectFilter.HasName named) when basic == BasicLand => BasicOrNamed + CardNamedPrefix + named.Name,
        ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Artifact }, ObjectFilter.CardManaValue value) =>
            $"artifact card with mana value {value.AtMost} or less",
        ObjectFilter.And(ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Ally }, ObjectFilter.HasCardType { Type: CardType.Creature }) =>
            "Ally creature card",
        ObjectFilter.HasCardSubtype subtype => $"{subtype.Subtype} card",
        _ when filter == BasicLand => "basic land card",
        _ => null,
    };
}

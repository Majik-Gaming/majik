using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Fixed-name library searches and their quantities (CR 701.23b, 701.24a).</summary>
internal static class NamedLibrarySearchWords
{
    private const string Head = "earch your library for ";
    private const string Tail = ", then shuffle";
    private const string Any = "any number of ";
    private const string UpTo = "up to ";

    internal static EffectDef.SearchForLands? Read(string text, Majik.Core.CardData.CardEntity? card = null)
    {
        if (text.Length <= Head.Length || text[0] is not ('s' or 'S')
            || !text.AsSpan(1).StartsWith(Head, StringComparison.Ordinal)
            || !text.EndsWith(Tail, StringComparison.Ordinal)
            || !text.Contains(NamedQualityWords.NameMarker, StringComparison.Ordinal)) return null;

        var body = text.AsSpan((Head.Length + 1)..^Tail.Length);
        var upTo = body.StartsWith(UpTo, StringComparison.Ordinal);
        var any = body.StartsWith(Any, StringComparison.Ordinal);
        var count = 1;
        if (upTo)
        {
            var split = body[UpTo.Length..].IndexOf(' ') + UpTo.Length;
            if (split <= UpTo.Length || (count = LineText.NumberOf(body[UpTo.Length..split].ToString())) < 2) return null;
            body = body[(split + 1)..];
        }
        else if (any)
        {
            count = EffectDef.SearchForLands.Unbounded;
            body = body[Any.Length..];
        }
        else if (body.StartsWith("a ", StringComparison.Ordinal)) body = body[2..];
        else return null;

        var several = count > 1;
        foreach (var (destination, saysCard) in Destinations)
        {
            var tail = Destination(destination, several, saysCard);
            if (!body.EndsWith(tail, StringComparison.Ordinal)) continue;
            if (NamedQualityWords.ReadCard(body[..^tail.Length], several, alternatives: !several, card: card) is not { } finds) return null;
            var search = new EffectDef.SearchForLands(finds, destination) { Count = count, UpTo = upTo || any, SaysCard = saysCard };
            return Print(search) is { } printed && printed.AsSpan(1).SequenceEqual(text.AsSpan(1)) ? search : null;
        }
        return null;
    }

    private static readonly (FoundLandsGo To, bool SaysCard)[] Destinations =
    [
        (FoundLandsGo.IntoYourHand, false), (FoundLandsGo.IntoYourHand, true),
        (FoundLandsGo.OntoTheBattlefield, false), (FoundLandsGo.OntoTheBattlefield, true),
        (FoundLandsGo.OntoTheBattlefieldTapped, false), (FoundLandsGo.OntoTheBattlefieldTapped, true),
    ];

    private static string Destination(FoundLandsGo to, bool several, bool saysCard)
    {
        var it = several ? (saysCard ? "those cards" : "them") : (saysCard ? "that card" : "it");
        var them = several ? "them" : "it";
        return to switch
        {
            FoundLandsGo.IntoYourHand => $", reveal {it}, put {them} into your hand",
            FoundLandsGo.OntoTheBattlefield => $", put {it} onto the battlefield",
            FoundLandsGo.OntoTheBattlefieldTapped => $", put {it} onto the battlefield tapped",
            _ => throw new ArgumentOutOfRangeException(nameof(to)),
        };
    }

    internal static string? Sought(EffectDef.SearchForLands search) =>
        NamedQualityWords.PrintCard(search.Finds, plural: search.Count > 1, alternatives: search.Count == 1);

    internal static string? Print(EffectDef.SearchForLands search)
    {
        if (search is not
            {
                Zones: SearchZones.Library, Searchers: LibrarySearchers.You, ManaValue: null,
                ShareALandType: false, UntapFoundIf: null, ConditionalShuffle: false, GraveyardFirst: false,
                SecondArticle: false, ThenPutInHand: false, TheCardOnTop: false, Reveal: null,
                To: FoundLandsGo.IntoYourHand or FoundLandsGo.OntoTheBattlefield or FoundLandsGo.OntoTheBattlefieldTapped,
            } || Sought(search) is not { } quality) return null;

        var amount = Amount(search.Count, search.UpTo);
        return amount is null ? null : "s" + Head + amount + quality
            + Destination(search.To, search.Count > 1, search.SaysCard) + Tail;
    }

    private static string? Amount(int count, bool upTo)
    {
        if (!upTo) return count == 1 ? "a " : null;
        if (count == EffectDef.SearchForLands.Unbounded) return Any;
        return count > 1 && LineText.NumberWord(count) is { } number ? UpTo + number + " " : null;
    }
}

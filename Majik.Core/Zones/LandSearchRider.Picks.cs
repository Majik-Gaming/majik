using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;

namespace Majik.Core.Zones;

public sealed partial record LandSearchRider
{
    // "basic land cards", "creature cards with mana value 1 or less": the noun is plural, not the last word.
    private static string Cards(string description)
    {
        const string noun = " card";
        var end = description.IndexOf(noun, StringComparison.Ordinal) + noun.Length;
        return end < noun.Length ? description : $"{description[..end]}s{description[end..]}";
    }

    private static string Number(int count) => count switch
    {
        2 => "two", 3 => "three", 4 => "four", 5 => "five", _ => $"{count}",
    };

    private async ValueTask<List<ICard>?> PickAsync(ResolutionContext searchCtx, Player searcher,
        IReadOnlyList<ICard>? shown, IReadOnlyList<ICard> library, bool searchesLibrary, bool searchesGraveyard)
    {
        if (Count == 0)
        {
            if (searchesLibrary)
                await LibrarySearch.PromptOnlyAsync(searchCtx, searcher, [], Label(0), revealReason: null,
                    shown, searchesLibrary, mayDecline: true).ConfigureAwait(false);
            return searcher.HasLost ? null : [];
        }
        var candidates = (shown ?? library).Where(Finds).ToList();
        var publicMatches = searchesGraveyard ? candidates.Count(static card => card.Zone == ZoneType.Graveyard) : 0;
        var maximum = Count == EffectDef.SearchForLands.Unbounded ? Math.Max(1, candidates.Count) : Count;
        var found = new List<ICard>(Math.Min(maximum, candidates.Count));
        // CR 701.23a, b. The searcher looks through the library even where nothing in it matches. Only a search for just
        // "a card" asks nothing then: the library is empty, so there is nothing to see.
        var looksWithNoMatches = searchesLibrary && (UpTo || HasQuality);
        while (found.Count < maximum && (looksWithNoMatches && found.Count == 0 || candidates.Count > 0))
        {
            var mayDecline = UpTo || HasQuality && publicMatches == 0;
            var destination = PickDestination == FoundLandsGo.TappedBattlefieldThenHand
                ? (found.Count == 0 ? FoundLandsGo.OntoTheBattlefieldTapped : FoundLandsGo.IntoYourHand)
                : PickDestination;
            var choice = new LibrarySearchPick(destination, found.Count == 0 ? [] : found.ToArray(), maximum - found.Count, mayDecline,
                LegacyChoice ?? SearchWorth.PickPolicy(Definition, PickDestination, Zones));
            var pick = await LibrarySearch.PromptOnlyAsync(searchCtx, searcher, candidates, Label(found.Count),
                    revealReason: null, shown, searchesLibrary, mayDecline, choice)
                .ConfigureAwait(false);
            if (searcher.HasLost) return null;
            if (pick is null) break;
            if (pick.Zone == ZoneType.Graveyard) publicMatches--;
            found.Add(pick);
            if (found.Count == maximum) break;
            candidates.Remove(pick);
            if (ShareALandType && found.Count == 1)
            {
                candidates.RemoveAll(card => !SharesALandType(pick, card));
                if (searchesGraveyard) publicMatches = candidates.Count(static card => card.Zone == ZoneType.Graveyard);
            }
        }
        return found;
    }

    // The words over one pick: which of several it is, and what a card after the first must share.
    private string Label(int found)
    {
        if (Destination == FoundLandsGo.TappedBattlefieldThenHand)
            return found == 0 ? $"{Description} to put onto the battlefield tapped" : $"{Description} to put into your hand";
        if (Count is 1 or EffectDef.SearchForLands.Unbounded) return Description;
        return ShareALandType && found > 0
            ? $"{Description} that shares a land type ({found + 1} of {Count})"
            : $"{Description} ({found + 1} of {Count})";
    }

    private static bool SharesALandType(ICard first, ICard other) => LandSubtypes.All
        .Any(type => CurrentCharacteristics.HasSubtype(first, type) && CurrentCharacteristics.HasSubtype(other, type));
}

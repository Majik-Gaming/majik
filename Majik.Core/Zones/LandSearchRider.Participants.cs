using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;

namespace Majik.Core.Zones;

public sealed partial record LandSearchRider
{
    /// <summary>"Each player may search their library …": in turn order each chooses whether to search and what to take
    /// (CR 101.4, 701.23), everything found enters the battlefield or goes to hand as one event, and then whoever
    /// searched shuffles (CR 701.24a). A player who declines looked at nothing and shuffles nothing.</summary>
    internal async ValueTask SearchEachAsync(ResolutionContext ctx, Player you, bool opponentsOnly, string sourceName)
    {
        var order = EachPlayer.Of(ctx, you, opponentsOnly);
        var searched = new List<(Player Searcher, IReadOnlyList<ICard> Found, bool Library)>(order.Count);
        foreach (var player in order)
        {
            if (player.HasLost) continue;
            if (await ChooseAsync(ctx, player, sourceName).ConfigureAwait(false) is { } chosen)
                searched.Add((player, chosen.Found, chosen.SearchesLibrary));
        }

        // CR 101.4, 101.4a: what is found stays face down until the last player has chosen, and is then revealed.
        foreach (var (searcher, found, _) in searched)
            if (!searcher.HasLost) RevealFound(searcher, found, sourceName);

        // CR 800.4a: who left during a later player's choice moves nothing.
        var moves = searched.Where(search => !search.Searcher.HasLost)
            .SelectMany(search => search.Found.Select(card => IntoHand
                ? new ZoneMove(card, ZoneType.Hand)
                : new ZoneMove(card, ZoneType.Battlefield, search.Searcher, EntersTapped)))
            .ToArray();
        if (moves.Length > 0)
        {
            if (IntoHand)
                await (ResolvingGame.Zones(ctx, null) ?? ZoneServiceRegistry.Get(searched[0].Searcher)!)
                    .MoveCardsToAsync(moves, ctx).ConfigureAwait(false);
            else
                await ZoneService.PutOntoBattlefieldAsync(moves, ctx, ZoneServiceRegistry.Get(searched[0].Searcher))
                    .ConfigureAwait(false);
        }

        foreach (var (searcher, _, library) in searched)
            if (!searcher.HasLost && (library || !ConditionalShuffle)) Shuffle(searcher, sourceName);
    }

    internal static SearchZones AvailableZones(Player player, SearchZones zones, out int? libraryLimit)
    {
        libraryLimit = (zones & SearchZones.Library) == 0 ? null : player.Game?.Services.Effects.LibrarySearchLimit(player);
        return libraryLimit == 0 ? zones & ~SearchZones.Library : zones;
    }

    // Everything up to the reveal: whether to search and what was found. Null when the search was not made and
    // there is nothing left to do.
    private async ValueTask<(List<ICard> Found, bool SearchesLibrary, ResolutionContext Context)?> ChooseAsync(
        ResolutionContext ctx, Player searcher, string sourceName)
    {
        var decisions = ctx.DecisionsOf(searcher);
        var searchCtx = ctx.AsYou(searcher);
        // CR 608.2d: do not offer an impossible optional search. A mandatory independent shuffle still happens.
        var available = AvailableZones(searcher, Zones, out var libraryLimit);
        if (available == 0) return Optional ? null : ([], false, searchCtx);
        if (Optional && decisions != null)
        {
            var tapped = EntersTapped ? " tapped" : string.Empty;
            var pronoun = Count == 1 ? "it" : "them";
            var put = Destination switch
            {
                FoundLandsGo.IntoYourGraveyard => $"put {pronoun} into your graveyard",
                FoundLandsGo.IntoExile => $"exile {pronoun}",
                FoundLandsGo.TopAfterShuffle => $"put {pronoun} on top",
                _ => IntoHand ? $"put {pronoun} into your hand" : $"put {pronoun} onto the battlefield{tapped}",
            };
            var sought = Count == 1
                ? $"{("aeiouAEIOU".Contains(Description[0]) ? "an" : "a")} {Description}"
                : Count == EffectDef.SearchForLands.Unbounded ? $"any number of {Cards(Description)}"
                    : $"{(UpTo ? "up to " : "")}{Number(Count)} {Cards(Description)}";
            var intent = Definition is { } search && SearchWorth.Gain(searcher, search,
                searchCtx.Game?.AsSeenBy(searcher), makingSearch: true) == 0 ? BotIntent.NoBenefit
                : IntoHand || Destination == FoundLandsGo.IntoYourGraveyard ? BotIntent.Tutor : BotIntent.Ramp;
            var yes = await Majik.Core.Decisions.EffectQuestions.MayAsync(
                    decisions, searcher, ctx.Game, $"Search your library for {sought} and {put}?",
                    intent, sourceName, ctx.Ct)
                .ConfigureAwait(false);
            if (!yes) return null;
        }

        var chosen = await LibrarySearch.ChooseZonesAsync(searchCtx, searcher, available).ConfigureAwait(false);
        if (searcher.HasLost) return null;
        var searchesLibrary = (chosen & SearchZones.Library) != 0;
        var searchesGraveyard = (chosen & SearchZones.Graveyard) != 0;
        var library = searchesLibrary ? searcher.Zones.Library.CardsView : [];
        var graveyard = searchesGraveyard ? searcher.Zones.Graveyard.CardsView : [];
        IReadOnlyList<ICard>? shown = searchesGraveyard || libraryLimit.HasValue
            ? [.. library.Take(libraryLimit ?? int.MaxValue), .. graveyard]
            : null;
        EventBusRegistry.Get(searcher)?.Publish(new ZonesSearchedEvent(searcher, chosen));

        var found = await PickAsync(searchCtx, searcher, shown, library, searchesLibrary, searchesGraveyard)
            .ConfigureAwait(false);
        return found is null ? null : (found, searchesLibrary, searchCtx);
    }
}

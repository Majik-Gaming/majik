using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;

namespace Majik.Core.Zones;

public sealed partial record LandSearchRider
{
    // Lands found together move as one event (CR 603.6a, 701.23h).
    private async ValueTask<IReadOnlyList<ICard>> MoveFoundAsync(List<ICard> found, Player searcher, ResolutionContext searchCtx)
    {
        var to = Destination switch
        {
            FoundLandsGo.IntoYourGraveyard => ZoneType.Graveyard,
            FoundLandsGo.IntoExile => ZoneType.Exile,
            _ => IntoHand ? ZoneType.Hand : ZoneType.Battlefield,
        };
        var zones = ResolvingGame.Zones(searchCtx, ZoneServiceRegistry.Get(searcher)) ?? Game.GameBuilder.BuildDetached().Services.Zones;
        if (zones.IsMovingSimultaneously)
        {
            // A replacement's contribution joins the pending event. It cannot observe a committed arrival yet.
            var proposals = found.Select((card, at) => Proposal(card,
                Destination == FoundLandsGo.TappedBattlefieldThenHand && at > 0 ? ZoneType.Hand : to)).ToArray();
            await zones.MoveCardsToAsync(proposals, searchCtx).ConfigureAwait(false);
            return [];
        }
        if (Destination == FoundLandsGo.TappedBattlefieldThenHand)
        {
            var hand = found.Count > 1 ? Proposal(found[1], ZoneType.Hand) : (ZoneMove?)null;
            var entered = await zones.MoveCardsReportingAsync([Proposal(found[0], to)], searchCtx).ConfigureAwait(false);
            if (hand is { } other && !searcher.HasLost)
                await zones.MoveCardsToAsync([other], searchCtx).ConfigureAwait(false);
            return LiveArrivals(entered, [found[0]], to);
        }
        var moved = await zones.MoveCardsReportingAsync([.. found.Select(card => Proposal(card, to))], searchCtx)
            .ConfigureAwait(false);
        return LiveArrivals(moved, found, to);

        ZoneMove Proposal(ICard card, ZoneType zone) => new(card, zone, zone == ZoneType.Battlefield ? searcher : null,
            zone == ZoneType.Battlefield && (EntersTapped || Destination == FoundLandsGo.TappedBattlefieldThenHand))
        {
            ExpectedObject = (card as Card)?.Ref,
        };
    }

    private static IReadOnlyList<ICard> LiveArrivals(IReadOnlyList<CommittedZoneMove> moves, List<ICard> found, ZoneType destination)
    {
        var arrived = moves.Where(move => move.To == destination).Select(move => move.Result).ToHashSet();
        return found.Where(card => card is Card concrete && arrived.Contains(concrete.Ref)).ToArray();
    }

    private async ValueTask<IReadOnlyList<ICard>> PutOnTopAsync(ResolutionContext searchCtx, Player searcher,
        IReadOnlyList<ICard> found, string sourceName, bool searchesLibrary)
    {
        IReadOnlyList<ICard> order = found;
        if (found.Count > 1 && searchCtx.DecisionsOf(searcher) is { } decisions)
        {
            var view = SearchWorth.PickView(searchCtx.Game?.AsSeenBy(searcher),
                new LibrarySearchPick(Destination, found, 0, false, SearchPickPolicy.Destination));
            order = await decisions.ChooseLookedOrderAsync(searcher, view, found,
                "Order the found cards from the top of your library", () => !searcher.HasLost, searchCtx.Ct, searchCtx)
                .ConfigureAwait(false);
        }
        if (searcher.HasLost) return [];
        if (searchesLibrary || !ConditionalShuffle)
            LibraryShuffle.ShufflePuttingOnTop(searcher, ShuffleReason ?? $"search:{sourceName}", order);
        return order;
    }
}

using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;

namespace Majik.Core.Zones;

/// <summary>
/// "… search their library for a … land card, put it onto the battlefield
/// [tapped], then shuffle" (CR 701.23, 701.24), and its use after a removal:
/// "Destroy (or exile) target X. Its controller / that player may search …".
/// Every card with that rider resolves through here (#4705):
/// <list type="bullet">
/// <item>the searcher is the target's controller as the effect starts to remove
/// it, whatever the target's card type (CR 608.2h);</item>
/// <item>the search follows the removal even when the permanent was not
/// destroyed (indestructible, regeneration): the text does not say "destroyed
/// this way" (CR 608.2c);</item>
/// <item>the caller checks that the target is still legal; with its only target
/// illegal the spell or ability does nothing (CR 608.2b).</item>
/// </list>
/// </summary>
/// <param name="Finds">Which cards the search can find.</param>
/// <param name="Description">What is searched for, without the article.</param>
public sealed record LandSearchRider(Func<ICard, bool> Finds, string Description)
{
    /// <summary>The land enters tapped.</summary>
    public bool EntersTapped { get; init; }

    /// <summary>"May search": the searcher chooses whether to. Without a
    /// search there is no shuffle.</summary>
    public bool Optional { get; init; } = true;

    /// <summary>Something more done to the found land once it is on the battlefield.</summary>
    public Action<Permanent>? OnEntered { get; init; }

    /// <summary>"Reveal it, put it into your hand" (CR 701.20a), in place of the battlefield.</summary>
    public bool IntoHand { get; init; }

    /// <summary>Which zones this one search can look in.</summary>
    public SearchZones Zones { get; init; } = SearchZones.Library;

    /// <summary>Whether to reveal the result. Searches to hand, the top and split destinations reveal by default.</summary>
    public bool? Reveal { get; init; }

    /// <summary>Whether the printed shuffle requires that the library was searched.</summary>
    public bool ConditionalShuffle { get; init; }

    /// <summary>Whether the printed count is a maximum even in a public zone.</summary>
    public bool UpTo { get; init; }

    /// <summary>A stated quality allows failure to find in the library (CR 701.23b, 701.23d).</summary>
    internal bool HasQuality { get; init; } = true;

    internal bool JudgesDestination { get; init; }

    internal string? ShuffleReason { get; init; }

    internal FoundLandsGo Destination { get; init; }

    /// <summary>How many cards are looked for across the chosen zones (CR 701.23a,b).</summary>
    public int Count { get; init; } = 1;

    /// <summary>Each card after the first shares a land type with the first (CR 205.3i).</summary>
    public bool ShareALandType { get; init; }

    /// <summary>"A basic land card" (CR 205.4c).</summary>
    public static LandSearchRider BasicLandCard { get; } = new(BasicLand.Is, "basic land card");

    /// <summary>"A land card with a basic land type" (CR 305.6): nonbasic
    /// Plains, Islands, Swamps, Mountains and Forests too.</summary>
    public static LandSearchRider LandCardWithABasicLandType { get; } = new(
        c => CurrentCharacteristics.HasType(c, CardType.Land)
            && BasicLandManaColors.Types.Any(s => CurrentCharacteristics.HasSubtype(c, s)),
        "land card with a basic land type");

    /// <summary>"Destroy target X. Its controller may search …" (CR 701.8).</summary>
    public ValueTask DestroyThenSearchAsync(ResolutionContext ctx, Permanent target, string sourceName) =>
        RemoveThenSearchAsync(ctx, target, sourceName,
            () => Fx.MoveToGraveyardAsync(target, ZoneMoveReason.Destroy, ctx));

    /// <summary>"Exile target X. Its controller may search …" (CR 701.13).</summary>
    public ValueTask ExileThenSearchAsync(ResolutionContext ctx, Permanent target, string sourceName) =>
        RemoveThenSearchAsync(ctx, target, sourceName, () => Fx.MoveToExileAsync(target, ctx));

    private async ValueTask RemoveThenSearchAsync(
        ResolutionContext ctx, Permanent target, string sourceName, Func<ValueTask> remove)
    {
        // Read before the move: off the battlefield it has no controller (CR 109.4).
        var controller = target.Controller ?? target.Owner;
        await remove().ConfigureAwait(false);
        if (controller != null) await SearchAsync(ctx, controller, sourceName).ConfigureAwait(false);
    }

    /// <summary><paramref name="searcher"/> searches their chosen zones, answered
    /// by their own seat (CR 701.23a). Returns the cards found.</summary>
    public async ValueTask<IReadOnlyList<ICard>> SearchAsync(ResolutionContext ctx, Player searcher, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(searcher);

        if (await ChooseAsync(ctx, searcher, sourceName).ConfigureAwait(false) is not { } chosen) return [];
        var (found, searchesLibrary, searchCtx) = chosen;
        RevealFound(searcher, found, sourceName);
        if (Destination == FoundLandsGo.TopAfterShuffle)
        {
            IReadOnlyList<ICard> order = found;
            if (found.Count > 1 && searchCtx.DecisionsOf(searcher) is { } decisions)
                order = await decisions.ChooseLookedOrderAsync(searcher, searchCtx.Game, found,
                    "Order the found cards from the top of your library", () => !searcher.HasLost, searchCtx.Ct, searchCtx)
                    .ConfigureAwait(false);
            if (!searcher.HasLost)
                LibraryShuffle.ShufflePuttingOnTop(searcher, ShuffleReason ?? $"search:{sourceName}", order);
            return order;
        }
        var moved = found.Count == 0 ? [] : await MoveFoundAsync(found, searcher, searchCtx).ConfigureAwait(false);
        if (searcher.HasLost) return [];
        foreach (var card in moved)
            if (card is Permanent entered && entered.IsPresentOnBattlefield) OnEntered?.Invoke(entered);

        // CR 701.23b / 701.24a — shuffle whether or not a card was found.
        if (searchesLibrary || !ConditionalShuffle) Shuffle(searcher, sourceName);
        return moved;
    }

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

    private void Shuffle(Player searcher, string sourceName) =>
        LibraryShuffle.ShuffleLibrary(searcher, ShuffleReason ?? $"search:{sourceName}");

    // "Reveal it / them, put … into your hand": what was found is revealed once the search is over, before it moves
    // (CR 701.20a, 608.2c).
    private void RevealFound(Player searcher, IReadOnlyList<ICard> found, string sourceName)
    {
        if (!(Reveal ?? (IntoHand || Destination is FoundLandsGo.TopAfterShuffle or FoundLandsGo.TappedBattlefieldThenHand)))
            return;
        foreach (var card in found) LibrarySearch.PublishRevealIfRequested(searcher, card, sourceName, card.Zone);
    }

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
            var yes = await Majik.Core.Decisions.EffectQuestions.MayAsync(
                    decisions, searcher, ctx.Game, $"Search your library for {sought} and {put}?",
                    IntoHand || Destination == FoundLandsGo.IntoYourGraveyard ? BotIntent.Tutor : BotIntent.Ramp, sourceName, ctx.Ct)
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
            var pick = await LibrarySearch.PromptOnlyAsync(searchCtx, searcher, candidates, Label(found.Count),
                    revealReason: null, shown, searchesLibrary, mayDecline,
                    qualified: JudgesDestination || Zones != SearchZones.Library
                        || Destination == FoundLandsGo.TappedBattlefieldThenHand,
                    toBattlefield: JudgesDestination && !IntoHand && Destination != FoundLandsGo.TopAfterShuffle)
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
        return (found, searchesLibrary, searchCtx);
    }

    internal static SearchZones AvailableZones(Player player, SearchZones zones, out int? libraryLimit)
    {
        libraryLimit = (zones & SearchZones.Library) == 0 ? null : player.Game?.Services.Effects.LibrarySearchLimit(player);
        return libraryLimit == 0 ? zones & ~SearchZones.Library : zones;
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

    private static bool SharesALandType(ICard first, ICard other) => LandSubtypes.All
        .Any(type => CurrentCharacteristics.HasSubtype(first, type) && CurrentCharacteristics.HasSubtype(other, type));
}

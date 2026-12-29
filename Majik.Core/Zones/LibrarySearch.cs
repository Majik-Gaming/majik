using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;

namespace Majik.Core.Zones;

/// <summary>The zones available to one search (CR 701.23a).</summary>
[Flags]
public enum SearchZones
{
    Library = 1,
    Graveyard = 2,
}

/// <summary>
/// CR 701.19a / CR 701.20a — shared entry point for "search your library
/// for X, then shuffle" effects. Encapsulates the canonical sequence so
/// every tutor in the codebase makes the same decisions about empty
/// candidate lists, agent prompting, and post-search shuffles.
///
/// The lesson from the silent-no-op bug (Green Sun's Zenith into a deck
/// containing zero green creatures): a player who is instructed to
/// search their library has STILL performed the search even if no
/// matching cards exist. Per CR 701.19a the player isn't required to
/// find anything, but the action still happened — UX-wise the human
/// agent must see the prompt (with the full library shown but no card
/// highlighted as eligible) and acknowledge it. And per CR 701.20a the
/// library is shuffled afterward regardless of whether a card was
/// actually moved.
///
/// Centralising this here means every tutor / search closure shares the
/// same empty-candidates + agent + shuffle semantics rather than each
/// effect re-deciding when to short-circuit.
/// </summary>
public static class LibrarySearch
{
    private const SearchZones Both = SearchZones.Library | SearchZones.Graveyard;
    internal static IReadOnlyList<string> ZoneChoices { get; } =
        Array.AsReadOnly(new[] { "Library and graveyard", "Library", "Graveyard" });

    internal static async ValueTask<SearchZones> ChooseZonesAsync(
        ResolutionContext ctx, Player searcher, SearchZones available)
    {
        if (available != Both || ctx.DecisionsOf(searcher) is not { } decisions) return available;
        var index = await decisions.ModeAsync(searcher, ctx.Game, ZoneChoices, intents: null, ctx.Ct).ConfigureAwait(false);
        return index switch
        {
            1 => SearchZones.Library,
            2 => SearchZones.Graveyard,
            _ => Both,
        };
    }

    /// <summary>Rules 701.23b, 701.24a. Search, reveal the chosen card before moving it to the hand,
    /// then shuffle even if the search found nothing. Returns the card found. A null
    /// <paramref name="revealReason"/> is a search that does not reveal.</summary>
    internal static async ValueTask<ICard?> RevealToHandAndShuffleAsync(
        ResolutionContext ctx, Player searcher, Func<ICard, bool> matches,
        string kindLabel, string? revealReason, string shuffleReason) =>
        (await RevealToHandAndShuffleAsync(ctx, searcher, matches, kindLabel, revealReason, shuffleReason, count: 1)
            .ConfigureAwait(false)).FirstOrDefault();

    /// <summary>The same for "up to <paramref name="count"/> cards" (Rule 701.23d): one pick at a time, all of them
    /// revealed once the search is over, and moved together.</summary>
    internal static async ValueTask<IReadOnlyList<ICard>> RevealToHandAndShuffleAsync(
        ResolutionContext ctx, Player searcher, Func<ICard, bool> matches,
        string kindLabel, string? revealReason, string shuffleReason, int count)
    {
        var candidates = searcher.Zones.Library.GetCards().Where(matches).ToList();
        var found = new List<ICard>(count);
        while (found.Count < count)
        {
            var label = count == 1 ? kindLabel : $"{kindLabel} ({found.Count + 1} of {count})";
            var pick = await PromptOnlyAsync(ctx, searcher, [.. candidates], label).ConfigureAwait(false);
            if (pick is null) break;
            found.Add(pick);
            candidates.Remove(pick);
            if (candidates.Count == 0) break;
        }
        foreach (var card in found) PublishRevealIfRequested(searcher, card, revealReason);
        await MoveToHandAsync(ctx, searcher, found).ConfigureAwait(false);
        LibraryShuffle.ShuffleLibrary(searcher, shuffleReason);
        return found;
    }

    /// <summary>Rules 701.20a, 701.24a: "search your library for X, reveal it, then shuffle and put that card on
    /// top". A search that finds nothing still shuffles.</summary>
    internal static async ValueTask<ICard?> RevealShuffleAndPutOnTopAsync(
        ResolutionContext ctx, Player searcher, Func<ICard, bool> matches,
        string kindLabel, string reason)
    {
        var candidates = searcher.Zones.Library.GetCards().Where(matches).ToList();
        var pick = await PromptOnlyAsync(ctx, searcher, candidates, kindLabel, reason).ConfigureAwait(false);
        if (pick is not null) searcher.Zones.Library.RemoveCard(pick);
        LibraryShuffle.ShuffleLibrary(searcher, reason);
        if (pick is not null) searcher.Zones.Library.InsertCardAt(0, pick);
        return pick;
    }

    /// <summary>Cards go to <paramref name="owner"/>'s hand in one move (Rule 603.6a), through the
    /// game's <see cref="ZoneService"/>. Not a draw.</summary>
    internal static async ValueTask MoveToHandAsync(ResolutionContext ctx, Player owner, IReadOnlyList<ICard> cards)
    {
        if (cards.Count == 0) return;
        if ((ResolvingGame.Zones(ctx, null) ?? ZoneServiceRegistry.Get(owner)) is { } zones)
            await zones.MoveCardsToAsync([.. cards.Select(card => new ZoneMove(card, ZoneType.Hand))], ctx)
                .ConfigureAwait(false);
        else
            ZoneService.MoveNonbattlefieldCards([.. cards], ZoneType.Hand);
    }

    /// <summary>
    /// PLAN 01 (Slice D) — async prompt-only. Reads the resolving player's
    /// agent + live game off <paramref name="ctx"/> and genuinely
    /// <c>await</c>s <see cref="IPlayerAgent.ChooseLibraryPickAsync"/> so
    /// every tutor routing through this primitive prompts for real instead
    /// of auto-picking <c>candidates[0]</c>. Falls back to
    /// <see cref="AgentRegistry"/> (and finally the deterministic first
    /// candidate) only when no agent is available on the context / registry.
    /// Does NOT shuffle — the caller owns the post-search shuffle.
    /// </summary>
    public static ValueTask<ICard?> PromptOnlyAsync(
        ResolutionContext ctx,
        Player searcher,
        IReadOnlyList<ICard> candidates,
        string kindLabel,
        string? revealReason = null) =>
        PromptOnlyAsync(ctx, searcher, candidates, kindLabel, revealReason, null, searchesLibrary: true, mayDecline: true);

    internal static async ValueTask<ICard?> PromptOnlyAsync(
        ResolutionContext ctx, Player searcher, IReadOnlyList<ICard> candidates, string kindLabel, string? revealReason,
        IReadOnlyList<ICard>? shown, bool searchesLibrary, bool mayDecline, bool qualified = false, bool toBattlefield = false)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(searcher);
        ArgumentNullException.ThrowIfNull(candidates);

        ICard? pick;
        var decisions = ctx.DecisionsOf(searcher);
        if (decisions != null)
        {
            // A hidden-zone search still shows the cards when nothing matches (CR 701.23b).
            // The question may require a pick when a public-zone match is available (CR 701.23a).
            var view = Players.Agents.SearchWorth.PickView(ctx.Game, toBattlefield, qualified);
            pick = await (shown is null
                ? decisions.SearchLibraryAsync(searcher, view, candidates, kindLabel, ctx.Ct, mayDecline)
                : decisions.SearchZonesAsync(searcher, view, shown, candidates, kindLabel, searchesLibrary, mayDecline, ctx.Ct))
                .ConfigureAwait(false);
        }
        else
        {
            // No agent available (shape / dispatcher test path) — deterministic
            // first-candidate behaviour matches the historical short-circuit.
            pick = candidates.Count > 0 ? candidates[0] : null;
        }

        // CR 701.23 — most tutors print "search …, reveal it, put it into your
        // hand". When the caller supplied a reveal reason AND a card was
        // actually found, make it public: publish one CardRevealedEvent tagged
        // ZoneType.Library so "whenever you reveal a card" payoffs + the
        // portal's reveal-flash UI observe the tutor reveal. The reveal fires
        // while the card is still in the library (before the caller moves it),
        // mirroring the printed sequence. Best-effort: no-op when no reason is
        // given (tutors that don't reveal — Wood Elves), nothing was found, or
        // no bus is registered. Same EventBusRegistry seam LibraryShuffle uses.
        PublishRevealIfRequested(searcher, pick, revealReason);
        return pick;
    }

    /// <summary>
    /// CR 701.23 — publish a single <see cref="CardRevealedEvent"/> for a
    /// tutored-and-revealed card. No-op when <paramref name="revealReason"/> is
    /// null (the tutor doesn't reveal), <paramref name="found"/> is null
    /// (nothing was found — a qualified library search may fail under CR 701.23b), or no
    /// <see cref="IEventBus"/> is registered for <paramref name="searcher"/>.
    /// The card is still in the library at this point, so the event is tagged
    /// <see cref="ZoneType.Library"/>.
    ///
    /// <para>Public so hand-rolled tutor closures that don't route their pick
    /// through <see cref="PromptOnlyAsync"/> (Fierce Empath, Civic Wayfinder,
    /// Recruiter of the Guard, Worldly Tutor's top-of-library closure, …) can
    /// surface the printed "reveal it" step with the same shape + the same
    /// <see cref="EventBusRegistry"/> seam.</para>
    /// </summary>
    public static void PublishRevealIfRequested(Player searcher, ICard? found, string? revealReason) =>
        PublishRevealIfRequested(searcher, found, revealReason, ZoneType.Library);

    internal static void PublishRevealIfRequested(Player searcher, ICard? found, string? revealReason, ZoneType from)
    {
        ArgumentNullException.ThrowIfNull(searcher);
        if (revealReason is null || found is null) return;
        // A tutor's caller makes the move after this method returns. Keep its found
        // object public until that move or the end of the resolving stack entry.
        if (from == ZoneType.Library) HiddenZoneReveals.DuringInstruction(found, from, searcher);
        var bus = EventBusRegistry.Get(searcher);
        bus?.Publish(new CardRevealedEvent(found, searcher, from, revealReason));
    }

    /// <summary>
    /// PLAN 01 (Slice D) — async <see cref="PromptOnlyAsync"/> followed by
    /// the CR 701.20a shuffle. Use from tutor effect closures built on the
    /// async <see cref="Effect"/> ctor so the search genuinely prompts.
    /// </summary>
    public static async ValueTask<ICard?> PromptAndShuffleAsync(
        ResolutionContext ctx,
        Player searcher,
        IReadOnlyList<ICard> candidates,
        string kindLabel,
        string shuffleReason,
        string? revealReason = null)
    {
        var pick = await PromptOnlyAsync(ctx, searcher, candidates, kindLabel, revealReason)
            .ConfigureAwait(false);
        // CR 701.20a — shuffle whether or not a card was found.
        LibraryShuffle.ShuffleLibrary(searcher, shuffleReason);
        return pick;
    }
}

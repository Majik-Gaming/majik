using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;

namespace Majik.Core.Zones;

/// <summary>
/// CR 701.15 — shared entry point for "reveal (or look at) the top N cards of
/// your library, you may put one matching card into [zone], rest into [zone]"
/// effects (Malevolent Rumble, Impulse, Sleight of Hand, See the
/// Unwritten and the rest of the reveal-and-choose family).
///
/// Centralises three things every reveal-and-choose effect previously
/// duplicated (and frequently got wrong):
/// <list type="bullet">
///   <item>Library underflow — "top N" when the library has fewer than
///   N cards reveals what's there (CR 121.2 / CR 701.15a).</item>
///   <item>Agent prompting — prompts the registered agent EVEN when the
///   eligible subset is empty so the player sees the reveal pile and
///   can't be silently no-opped (same UX principle as the empty-tutor
///   modal shipped for <see cref="LibrarySearch"/>).</item>
///   <item>Zone routing — moves the picked + leftover cards through
///   <see cref="ZoneServiceRegistry"/> when registered, so ETB triggers
///   fire on the picked card and graveyard-leaves observers see the
///   discarded cards.</item>
/// </list>
///
/// Replaces the historical
/// <c>top4.FirstOrDefault(c => c.HasType(...))</c> auto-pick scattered
/// across every "may put one of them into …" factory / template.
/// </summary>
public static class RevealAndChoose
{
    /// <summary>
    /// PLAN 01 (Slice D) — async reveal-and-choose. Reads the resolving
    /// player's agent + live game off <paramref name="ctx"/> and genuinely
    /// <c>await</c>s <see cref="IPlayerAgent.ChooseFromRevealedAsync"/> so
    /// every reveal-and-choose effect routing through this primitive prompts
    /// for real instead of auto-picking the first eligible card. Falls back
    /// to <see cref="AgentRegistry"/> (then the deterministic first eligible)
    /// only when no agent is available.
    /// </summary>
    /// <param name="reveals">The card says "reveal": every player is shown the
    /// cards, before the choice (CR 701.20a). False for "look at" and mill
    /// wordings. Every caller states which its text says.</param>
    public static async ValueTask<ICard?> RevealTopAndChooseAsync(
        ResolutionContext ctx,
        Player caster,
        int count,
        Func<ICard, bool> eligiblePredicate,
        bool optional,
        string label,
        ZoneType pickedDestination,
        ZoneType restDestination,
        string sourceTag,
        bool reveals,
        IReadOnlyCollection<Player>? pickedFaceDownLookers = null,
        bool restInAnyOrder = false)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(eligiblePredicate);
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(sourceTag);
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));

        // Snapshot the reveal pile (library may be shorter than `count`).
        var revealed = caster.Zones.Library.GetCards().Take(count).ToList();
        if (revealed.Count == 0)
        {
            // Nothing to reveal — empty library yields no prompt and no
            // card moves. Caller (the spell effect) is responsible for
            // any unconditional side-effects (e.g. Malevolent Rumble's
            // token creation) that don't gate on library size.
            return null;
        }

        using var showing = ShowLibraryCards(caster, revealed, sourceTag, reveals);
        revealed.RemoveAll(card => !showing.Shows(card));
        if (revealed.Count == 0) return null;

        var eligible = revealed.Where(eligiblePredicate).ToList();

        // Prompt the agent (when one is registered) — EVEN with empty
        // eligible so the player sees the reveal pile and acknowledges
        // the failed pick. Falls back to the deterministic first-
        // eligible when no agent is registered (matches the historical
        // FirstOrDefault auto-pick the helper replaces).
        ICard? picked;
        var decisions = ctx.DecisionsOf(caster);
        if (decisions != null)
        {
            // PLAN 01 (Slice D) — genuinely prompt off the live context.
            picked = await Majik.Core.Decisions.EffectQuestions.FromRevealedAsync(
                decisions, caster, ctx.Game, revealed, eligible, optional, label, ctx.Ct).ConfigureAwait(false);
        }
        else
        {
            // No agent registered (shape / dispatcher test path) — auto-
            // pick the first eligible when present, decline otherwise.
            picked = eligible.Count > 0 ? eligible[0] : null;
        }

        // Move the picked card to its destination + every other revealed
        // card to the rest destination. Use ZoneServiceRegistry when
        // available so ETB triggers / CardMovedEvent fire; fall back to
        // raw zone mutation for shape tests.
        if (picked is not null && !showing.Shows(picked)) picked = null;
        var zones = ZoneServiceRegistry.Get(caster);
        var together = new List<ZoneMove>(revealed.Count);
        var rest = new List<ICard>(revealed.Count);
        foreach (var card in revealed)
        {
            if (!showing.Shows(card)) continue;
            var isPicked = ReferenceEquals(card, picked);
            var dest = isPicked ? pickedDestination : restDestination;
            // CR 406.3 — the picked card exiled face down ("Exile one face down").
            if (isPicked && pickedFaceDownLookers != null && dest == ZoneType.Exile)
            {
                if (zones != null) zones.ExileFaceDown(card, ZoneType.Library, pickedFaceDownLookers, caster);
                else
                {
                    ZoneService.MoveNonbattlefieldCards([card], ZoneType.Exile);
                    (card as Card)?.MarkExiledFaceDown(pickedFaceDownLookers);
                }
            }
            else if (!isPicked && restInAnyOrder && dest == ZoneType.Library) rest.Add(card);
            else together.Add(new ZoneMove(card, dest, caster));
        }
        // CR 603.6a, 603.10a — the cards one instruction moves are moved together. The awaited move asks the choices
        // made as a card enters (#4710).
        if (zones != null) await zones.MoveCardsToAsync(together, ctx).ConfigureAwait(false);
        else ZoneService.MoveNonbattlefieldCards(together);
        if (rest.Count > 0)
            await LibraryBottom.PutInChosenOrderAsync(ctx, caster, rest, showing).ConfigureAwait(false);

        return picked;
    }

    /// <summary>Rules 701.20a, 608.2c: "look at the top <paramref name="count"/> cards. You may reveal up to
    /// <paramref name="max"/> [eligible] cards from among them and put them into your hand. Put the rest on the bottom in
    /// a random order", or in any order when <paramref name="anyOrder"/>. A card taken is revealed before it moves; a seat may decline.</summary>
    internal static async ValueTask<IReadOnlyList<ICard>> LookRevealAndTakeAsync(
        ResolutionContext ctx, Player player, int count, Func<ICard, bool> eligible, string label, string reason, int max = 1,
        Func<IReadOnlyList<ICard>, ICard?>? choose = null, bool anyOrder = false, bool mustTake = false,
        bool revealAll = false, bool revealTaken = true, ZoneType to = ZoneType.Hand)
    {
        var looked = player.Zones.Library.GetCards().Take(count).ToList();
        if (looked.Count == 0) return [];
        using var looking = ShowLibraryCards(player, looked, reason, reveals: revealAll);
        var candidates = looked.Where(eligible).ToList();
        var taken = choose is not null
            ? candidates.Count > 0 && choose(candidates) is { } chosen && candidates.Contains(chosen) ? [chosen] : []
            // CR 608.2c, 609.3 — "put all ... into your hand" and an exact number with no more to choose from ask nothing.
            : mustTake && candidates.Count <= max ? candidates
            : await ChooseUpToAsync(ctx, player, looked, candidates, max, label, revealed: revealAll, mustTake)
                .ConfigureAwait(false);
        // CR 800.4a — a player who left the game during the choice is moved nothing.
        if (player.HasLost) return [];
        if (revealTaken && !revealAll)
            foreach (var card in taken) LibrarySearch.PublishRevealIfRequested(player, card, reason);
        if (to == ZoneType.Battlefield)
            await ZoneService.PutOntoBattlefieldAsync([.. taken.Select(card => new ZoneMove(card, to, player))], ctx)
                .ConfigureAwait(false);
        else
            await LibrarySearch.MoveToHandAsync(ctx, player, taken).ConfigureAwait(false);
        // A card that could not be moved is still in the library and goes with the rest.
        var rest = looked.Where(card => !taken.Contains(card) || card.Zone == ZoneType.Library);
        if (anyOrder) await LibraryBottom.PutInChosenOrderAsync(ctx, player, rest, looking).ConfigureAwait(false);
        else LibraryBottom.PutInRandomOrder(player, rest, looking);
        return taken;
    }

    /// <summary>A seat picks up to <paramref name="max"/> of <paramref name="candidates"/>, one at a time, and may stop.
    /// With nobody to ask, the first ones.</summary>
    internal static async ValueTask<List<ICard>> ChooseUpToAsync(
        ResolutionContext ctx, Player player, IReadOnlyList<ICard> shown, IReadOnlyList<ICard> candidates, int max,
        string label, bool revealed, bool mustTake = false)
    {
        var left = candidates.ToList();
        var taken = new List<ICard>();
        var decisions = ctx.DecisionsOf(player);
        while (taken.Count < max && left.Count > 0)
        {
            var pick = decisions is null || !decisions.IsSeated(player) ? left[0]
                : mustTake
                    ? await Majik.Core.Decisions.EffectQuestions.FromLookedAtAsync(
                        decisions, player, ctx.Game, shown, left, label, ctx.Ct, mayDecline: false).ConfigureAwait(false)
                : revealed
                    ? await Majik.Core.Decisions.EffectQuestions.FromRevealedAsync(
                        decisions, player, ctx.Game, shown, left, optional: true, label, ctx.Ct).ConfigureAwait(false)
                    : await Majik.Core.Decisions.EffectQuestions.FromLookedAtAsync(
                        decisions, player, ctx.Game, shown, left, label, ctx.Ct).ConfigureAwait(false);
            if (pick is null || !left.Remove(pick)) break;
            taken.Add(pick);
        }
        return taken;
    }

    /// <summary>Rule 701.20a: "reveal cards from the top of your library until ...". Every card up to and including the
    /// <paramref name="count"/>th that <paramref name="stops"/> describes is revealed, or the whole library. The cards
    /// stay in the library; the caller moves them while the scope is open.</summary>
    internal static (HiddenZoneReveals.Scope Showing, List<ICard> Revealed, List<ICard> Hits) RevealUntil(
        Player player, Func<ICard, bool> stops, string reason, int count = 1)
    {
        var (revealed, hits) = FindUntil(player, stops, count);
        return (ShowLibraryCards(player, revealed, reason, reveals: true), revealed, hits);
    }

    internal static (List<ICard> Revealed, List<ICard> Hits) FindUntil(
        Player player, Func<ICard, bool> stops, int count)
    {
        var revealed = new List<ICard>();
        var hits = new List<ICard>();
        var cards = player.Zones.Library.CardsView;
        for (var i = 0; i < cards.Count && hits.Count < count; i++)
        {
            var card = cards[i];
            revealed.Add(card);
            if (stops(card)) hits.Add(card);
        }
        return (revealed, hits);
    }

    /// <summary>CR 701.20a. Publish public reveals while every seat can see the shown cards.</summary>
    internal static HiddenZoneReveals.Scope ShowLibraryCards(Player player, IReadOnlyList<ICard> cards, string reason, bool reveals,
        IEventBus? eventBus = null, bool knownAfterDraw = false)
    {
        var showing = HiddenZoneReveals.Show(cards, ZoneType.Library, reveals ? null : [player],
            knownAfterDraw: reveals && knownAfterDraw);
        try
        {
            if (reveals && (eventBus ?? player.Game?.Services.EventBus) is { } bus)
                foreach (var card in cards)
                    if (showing.Shows(card)) bus.Publish(new CardRevealedEvent(card, player, ZoneType.Library, reason));
            return showing;
        }
        catch
        {
            showing.Dispose();
            throw;
        }
    }

    /// <summary>
    /// #3795 — CR 701.20, 608.2d: "<i>player</i> reveals their hand [or: look
    /// at <i>player</i>'s hand]. You [may] choose a <i>[filter]</i> card from
    /// it." The one asking site for every "choose a card from a revealed (or
    /// looked-at) hand" effect: the chooser's seat (<see cref="ResolutionContext.DecisionsOf"/>,
    /// never an agent captured when the card was built) is shown the whole
    /// hand with the cards it may choose (<see cref="IPlayerAgent.ChooseFromRevealedAsync"/>,
    /// a reveal prompt), and picks one; when <paramref name="optional"/> it may
    /// choose none. A pick outside the eligible cards is refused: it is
    /// treated as a decline when optional, else the first eligible card is
    /// taken. No eligible card: nothing is asked and null is returned. No seat
    /// (a shape-only build): the first eligible card.
    /// The caller reveals the hand (<c>RevealHelper.RevealHand</c>) for as long
    /// as the choice is made, and does what the card says with the pick.
    /// </summary>
    public static async ValueTask<ICard?> ChooseFromHandAsync(
        ResolutionContext ctx,
        Player chooser,
        Player handOwner,
        Func<ICard, bool> eligiblePredicate,
        bool optional,
        string label)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(chooser);
        ArgumentNullException.ThrowIfNull(handOwner);
        ArgumentNullException.ThrowIfNull(eligiblePredicate);
        var hand = handOwner.Zones.Hand.GetCards().ToList();
        return await ChooseAmongRevealedAsync(ctx, chooser, hand, hand.Where(eligiblePredicate).ToList(), optional, label)
            .ConfigureAwait(false);
    }

    /// <summary>As <see cref="ChooseFromHandAsync"/>, for an effect that names
    /// the eligible cards itself (<paramref name="eligible"/> among
    /// <paramref name="revealed"/>).</summary>
    public static async ValueTask<ICard?> ChooseAmongRevealedAsync(
        ResolutionContext ctx,
        Player? chooser,
        IReadOnlyList<ICard> revealed,
        IReadOnlyList<ICard> eligible,
        bool optional,
        string label, BotIntent intent = BotIntent.None)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (eligible.Count == 0) return null;
        // A context with no controller (a legacy direct call) asks its own agent.
        var decisions = chooser is not null ? ctx.DecisionsOf(chooser)
            : ctx.Agent is { } handed ? Majik.Core.Decisions.AgentDecisions.Of(handed) : null;
        if (decisions is null) return eligible[0];
        return await Majik.Core.Decisions.EffectQuestions.FromRevealedAsync(
                decisions, (chooser ?? ctx.Controller ?? eligible[0].Owner)!, ctx.Game, revealed, eligible, optional,
                label, ctx.Ct, intent)
            .ConfigureAwait(false);
    }
}

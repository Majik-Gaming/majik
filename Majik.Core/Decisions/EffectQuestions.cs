using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Dungeons;
using Majik.Core.Game;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Decisions;

internal sealed record DungeonDecisionContext(string Prompt, IReadOnlyList<DungeonChoices.Offer> Offers)
    : DecisionContext(DecisionReason.Venture, Prompt);

/// <summary>
/// The questions many effects ask in the same words, each as its decision
/// record, on the channel a caller names (card code names its context's,
/// <c>ResolutionContext.Decisions</c>). The channel judges the answer; no
/// caller checks it.
/// </summary>
internal static class EffectQuestions
{
    /// <summary>A "you may".</summary>
    public static Task<bool> MayAsync(
        this IDecisions decisions, Player player, GameContext? view, string question, BotIntent intent,
        string? sourceName, CancellationToken ct = default) =>
        decisions.Ask(
            new YesNo(player, new DecisionContext(DecisionReason.May, question)
            {
                View = view,
                Intent = intent,
                SourceName = sourceName,
            }),
            ct);

    /// <summary>CR 700.2 — one mode of <paramref name="modes"/>, by index.</summary>
    public static async Task<int> ModeAsync(
        this IDecisions decisions, Player player, GameContext? view, IReadOnlyList<string> modes,
        IReadOnlyList<BotIntent>? intents, CancellationToken ct = default)
    {
        var chosen = await decisions.Ask(
            new ChooseOption(player, new DecisionContext(DecisionReason.Modes) { View = view }, modes)
            {
                Intents = intents,
            },
            ct).ConfigureAwait(false);
        return chosen is { Count: > 0 } ? chosen[0] : 0;
    }

    /// <summary>Which dungeon to venture into (CR 701.49a).</summary>
    public static Task<int> DungeonAsync(
        this IDecisions decisions, Player player, GameContext? view, IReadOnlyList<DungeonDefinition> dungeons,
        CancellationToken ct = default) =>
        VentureAsync(decisions, player, view, "Choose a dungeon to venture into.",
            dungeons.Select(d => new DungeonChoices.Offer($"{d.Name} — {d.Rooms[0].Name}: {d.Rooms[0].Text}", d.Rooms[0])).ToArray(), ct);

    /// <summary>Which room to move the venture marker into (CR 309.5a).</summary>
    public static Task<int> RoomAsync(
        this IDecisions decisions, Player player, GameContext? view, IReadOnlyList<DungeonRoomDefinition> rooms,
        CancellationToken ct = default) =>
        VentureAsync(decisions, player, view, "Choose the next room.",
            rooms.Select(room => new DungeonChoices.Offer($"{room.Name} — {room.Text}", room)).ToArray(), ct);

    private static async Task<int> VentureAsync(
        IDecisions decisions, Player player, GameContext? view, string question, IReadOnlyList<DungeonChoices.Offer> options,
        CancellationToken ct)
    {
        var context = new DungeonDecisionContext(question, options) { View = view };
        var chosen = await decisions.Ask(
            new ChooseOption(player, context, options.Select(option => option.Text).ToArray()),
            ct).ConfigureAwait(false);
        return chosen is { Count: > 0 } ? chosen[0] : 0;
    }

    /// <summary>The X of <paramref name="source"/>, from 0. No upper bound is
    /// put to the seat: the asking effect takes as much of the answer as can
    /// be paid.</summary>
    public static Task<int> XAsync(
        this IDecisions decisions, Player player, GameContext? view, ICard source, CancellationToken ct = default) =>
        decisions.Ask(
            new ChooseNumber(player, new DecisionContext(DecisionReason.X) { View = view, Source = source }), ct);

    /// <summary>A color of mana; <paramref name="suggested"/> where nobody says.</summary>
    public static Task<ManaColor> ManaColorAsync(
        this IDecisions decisions, Player player, GameContext? view, string label, ManaColor suggested,
        CancellationToken ct = default) =>
        decisions.Ask(
            new ChooseOne<ManaColor>(
                player,
                new DecisionContext(DecisionReason.Color, label) { View = view, Intent = BotIntent.Ramp },
                ChannelAgent.FiveColors)
            {
                Suggested = suggested,
            },
            ct);

    /// <summary>Cards separated into two piles.</summary>
    public static async Task<(IReadOnlyList<ICard> PileOne, IReadOnlyList<ICard> PileTwo)> TwoPilesAsync(
        this IDecisions decisions, Player player, GameContext? view, IReadOnlyList<ICard> objects, BotIntent intent,
        CancellationToken ct = default)
    {
        var separated = await decisions.Ask(
            new Separate(player, new DecisionContext(DecisionReason.Piles) { View = view, Intent = intent }, objects),
            ct).ConfigureAwait(false);
        return (separated.Kept, separated.Rest);
    }

    /// <summary>CR 700.4 — a designated player separates the surviving revealed cards.</summary>
    public static async Task<Separation?> TwoPilesAsync(
        this Abilities.ResolutionContext resolution, Player chooser, IReadOnlyList<ICard> cards,
        BotIntent intent, bool opponentChooses, IDecisions? through = null)
    {
        if (cards.Count == 0) return null;
        var question = new Separate(chooser,
            resolution.ForObject(new DecisionContext(DecisionReason.Piles)
            {
                View = resolution.Game?.AsSeenBy(chooser),
                Intent = intent,
            }, opponentChooses: opponentChooses),
            cards);
        if (chooser.Game is { Players.Count: > 2 })
        {
            var held = HeldChoiceCards.Capture(cards);
            question = question with
            {
                RebuildAfterDeparture = original => held.StillHere() is { Count: > 0 } live
                    ? (Separate)original with { Cards = live } : null,
            };
        }
        return await (through ?? resolution.Decisions).Ask(question, resolution.Ct).ConfigureAwait(false);
    }

    /// <summary>One of two piles: 0 or 1.</summary>
    public static async Task<int> PileAsync(
        this IDecisions decisions, Player player, GameContext? view, IReadOnlyList<ICard> pileOne,
        IReadOnlyList<ICard> pileTwo, string label, BotIntent intent, CancellationToken ct = default)
    {
        var chosen = await decisions.Ask(
            new ChooseOption(
                player,
                new DecisionContext(DecisionReason.Pile, label) { View = view, Intent = intent },
                ChannelAgent.TwoPileNames)
            {
                Piles = new TwoPiles(pileOne, pileTwo),
            },
            ct).ConfigureAwait(false);
        return chosen is { Count: > 0 } ? chosen[0] : 0;
    }

    /// <summary>CR 701.16 — the choice disappears if the player can no longer sacrifice either pile.</summary>
    public static async Task<IReadOnlyList<ICard>?> PileToSacrificeAsync(
        this Abilities.ResolutionContext resolution, Player player, IReadOnlyList<ICard> one,
        IReadOnlyList<ICard> two, IDecisions decisions)
    {
        const string label = "Choose a pile to sacrifice";
        if (!decisions.IsSeated(player)) return one;
        if (player.Game is not { Players.Count: > 2 })
        {
            var index = await decisions.PileAsync(player, resolution.Game, one, two, label,
                BotIntent.Removal, resolution.Ct).ConfigureAwait(false);
            return index == 1 ? two : one;
        }

        var first = HeldChoiceCards.Capture(one);
        var second = HeldChoiceCards.Capture(two);
        var piles = new TwoPiles(one, two);
        var question = new ChooseOption(player,
            resolution.ForObject(new DecisionContext(DecisionReason.Pile, label)
            {
                View = resolution.Game?.AsSeenBy(player),
                Intent = BotIntent.Removal,
            }), ChannelAgent.TwoPileNames)
        {
            Piles = piles,
            RebuildAfterDeparture = original =>
            {
                if (player.HasLost) return null;
                IReadOnlyList<ICard> Controlled(HeldChoiceCards cards) =>
                    cards.StillHere().Where(card => card.Controller == player).ToList();
                piles = new TwoPiles(Controlled(first), Controlled(second));
                return piles.One.Count + piles.Two.Count > 0 ? (ChooseOption)original with { Piles = piles } : null;
            },
        };
        var chosen = await decisions.Ask(question, resolution.Ct).ConfigureAwait(false);
        return chosen is null ? null : chosen is [1] ? piles.Two : piles.One;
    }

    /// <summary>CR 614.12 — a yes or no answered as a permanent enters, shown with the card.</summary>
    public static Task<bool> AsEntersAsync(
        this IDecisions decisions, Player player, GameContext? view, string question, string sourceName,
        CancellationToken ct = default) =>
        decisions.Ask(
            new YesNo(player, new DecisionContext(DecisionReason.AsEnters, question)
            {
                View = view,
                SourceName = sourceName,
            }),
            ct);

    /// <summary>CR 401.4, 701.20e: order the looked-at cards on top, first on top. The chooser alone sees the
    /// question or singleton look. CR 400.7: an answer to a displaced top does not rearrange its replacements.</summary>
    public static async Task<IReadOnlyList<ICard>> ReorderTopAsync(
        this IDecisions decisions, Player chooser, Player libraryOwner, GameContext? view, int n, string label,
        CancellationToken ct = default, ResolutionContext? resolution = null, bool rememberOrder = false)
    {
        ct.ThrowIfCancellationRequested();
        if (chooser.HasLost || libraryOwner.HasLost) return [];
        var library = (Zone)libraryOwner.Zones.Library;
        var peeked = library.CardsView.Take(n).ToArray();
        if (peeked.Length == 0) return peeked;

        var held = HeldChoiceCards.Capture(peeked);
        bool StillCurrent() => !chooser.HasLost && !libraryOwner.HasLost && held.MatchesPrefix(library.ActualCardsView);

        if (peeked.Length == 1 || !decisions.IsSeated(chooser))
        {
            Majik.Core.Events.LookAt.Publish(
                Majik.Core.Events.EventBusRegistry.Get(chooser) ?? Majik.Core.Events.EventBusRegistry.Get(libraryOwner),
                chooser, libraryOwner, ZoneType.Library, peeked, label);
            if (!StillCurrent()) return [];
            if (rememberOrder) HiddenZoneReveals.RememberLibraryOrder(peeked, chooser);
            return peeked;
        }

        // CR 701.20d–e. A shuffle clears these private looks and changes their object identities,
        // even when the cards happen to return to the same positions.
        using var looking = RevealAndChoose.ShowLibraryCards(chooser, peeked, label, reveals: false);
        if (rememberOrder)
            Majik.Core.Events.LookAt.Publish(Majik.Core.Events.EventBusRegistry.Get(chooser),
                chooser, libraryOwner, ZoneType.Library, peeked, label);
        if (!StillCurrent()) return [];
        var order = await decisions.ChooseLookedOrderAsync(chooser, view, peeked, label, StillCurrent, ct, resolution)
            .ConfigureAwait(false);
        if (!StillCurrent() || !decisions.IsSeated(chooser) || order.Count == 0) return [];
        library.ReorderLibraryTop(order);
        if (rememberOrder) HiddenZoneReveals.RememberLibraryOrder(order, chooser);
        return order;
    }

    internal static async ValueTask<IReadOnlyList<ICard>> ChooseLookedOrderAsync(this IDecisions decisions, Player chooser,
        GameContext? view, IReadOnlyList<ICard> cards, string label, Func<bool> stillCurrent, CancellationToken ct,
        ResolutionContext? resolution)
    {
        if (cards.Count <= 1 || !decisions.IsSeated(chooser)) return cards;
        var question = new DecisionContext(DecisionReason.ReorderLibrary, label)
        {
            View = view,
            Intent = BotIntent.LibraryReorder,
        };
        var order = await decisions.Ask(new ChooseOrder<ICard>(chooser, resolution?.ForObject(question) ?? question, cards)
        {
            RebuildAfterDeparture = original => stillCurrent() ? original : null,
        }, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return order ?? [];
    }

    // A card taken from a library. The record says what the asked player looks
    // at (ChooseOne.Shown), and a person is shown that and nothing more: a
    // library is hidden (CR 401.2) except to the player searching it or to the
    // cards an effect has them look at. Asked under another player's control,
    // the controller sees the same (CR 724.1).

    /// <summary>
    /// CR 701.23a — a card found by a search of <paramref name="searcher"/>'s
    /// library: they look at all of it. A candidate from elsewhere ("your
    /// library and/or graveyard") is shown with it. A search for a card with a
    /// stated quality may find nothing (CR 701.23b), as may a "you may" or an
    /// "up to". <paramref name="mayDecline"/> is false where a card must be
    /// taken; the channel then refuses "none", and the seat's prompt offers none
    /// (#5199). A search for just "a card" must find one (CR 701.23d); the
    /// searches do not all say so yet (#5132).
    /// </summary>
    public static Task<ICard?> SearchLibraryAsync(
        this IDecisions decisions, Player searcher, GameContext? view, IReadOnlyList<ICard> candidates,
        string label, CancellationToken ct = default, bool mayDecline = true)
    {
        var library = searcher.Zones.Library.GetCards().ToList();
        library.AddRange(candidates.Except(library).ToList());
        return decisions.Ask(
            LibraryCard(DecisionReason.LibrarySearch, searcher, view, library, candidates, label, mayDecline), ct);
    }

    internal static Task<ICard?> SearchZonesAsync(
        this IDecisions decisions, Player searcher, GameContext? view, IReadOnlyList<ICard> shown,
        IReadOnlyList<ICard> candidates, string label, bool searchesLibrary, bool mayDecline, CancellationToken ct) =>
        decisions.Ask(LibraryCard(searchesLibrary ? DecisionReason.LibrarySearch : DecisionReason.LookedAt, searcher,
            view, shown, candidates, label, mayDecline), ct);

    /// <summary>
    /// CR 701.20e — one of <paramref name="candidates"/> among
    /// <paramref name="lookedAt"/>, the cards an effect has the player look at
    /// (the top few of a library, cards revealed, milled or exiled). Only
    /// those are shown; this is not a search. <paramref name="mayDecline"/> is
    /// false where a card must be taken: "put one of them into your hand" (CR
    /// 608.2d). The channel then refuses "none", and the seat's prompt offers
    /// none (#5199).
    /// </summary>
    public static Task<ICard?> FromLookedAtAsync(
        this IDecisions decisions, Player player, GameContext? view, IReadOnlyList<ICard> lookedAt,
        IReadOnlyList<ICard> candidates, string label, CancellationToken ct = default, bool mayDecline = true) =>
        FromLookedAtAsync(decisions, player, view, lookedAt, candidates, label, casting: null, ct, mayDecline);

    internal static Task<ICard?> FromLookedAtAsync(
        this IDecisions decisions, Player player, GameContext? view, IReadOnlyList<ICard> lookedAt,
        IReadOnlyList<ICard> candidates, string label, Game.EffectCast? casting, CancellationToken ct, bool mayDecline = true,
        LibraryDistributionPick? distribution = null) =>
        decisions.Ask(
            LibraryCard(DecisionReason.LookedAt, player, view, [.. lookedAt], candidates, label, mayDecline, casting, distribution), ct);

    private static ChooseOne<ICard> LibraryCard(
        DecisionReason reason, Player player, GameContext? view, IReadOnlyList<ICard> shown,
        IReadOnlyList<ICard> candidates, string label, bool mayDecline, Game.EffectCast? casting = null,
        LibraryDistributionPick? distribution = null) =>
        new(
            player,
            new DecisionContext(reason, label)
            {
                View = distribution is null ? view : view?.ForLibraryDistribution(distribution),
                Intent = BotIntent.Tutor,
                Casting = casting,
            },
            candidates,
            mayDecline)
        {
            Shown = shown,
        };

    // A card picked from a hand, the battlefield, a pile or revealed cards
    // (#5172). Each says whether none may be taken. Where one must be (CR
    // 609.3), the channel refuses "none" and a card that was not offered, and
    // takes the asking code's own pick; the caller offers at least one.

    /// <summary>A card of a hand that must be chosen.</summary>
    /// <param name="handOf">Whose hand, where it is not the asked player's own
    /// ("you choose a card from it").</param>
    /// <param name="otherwise">The pick where the seat gives none; the first
    /// candidate when not given.</param>
    public static async Task<ICard> FromHandAsync(
        this IDecisions decisions, Player player, IReadOnlyList<ICard> candidates, BotIntent intent,
        Player? handOf = null, ICard? otherwise = null, CancellationToken ct = default) =>
        (await decisions.Ask(HandCard(player, handOf, candidates, intent, optional: false, otherwise), ct)
            .ConfigureAwait(false))!;

    /// <summary>"You may": a card of the player's hand, or none.</summary>
    /// <param name="prompt">What the card is for, as a person's screen says it; a general wording when empty.</param>
    public static Task<ICard?> MayFromHandAsync(
        this IDecisions decisions, Player player, IReadOnlyList<ICard> candidates, BotIntent intent,
        CancellationToken ct = default, string prompt = "") =>
        decisions.Ask(HandCard(player, null, candidates, intent, optional: true, otherwise: null, prompt), ct);

    /// <summary>CR 608.2g: "you may cast that card", asked as something resolves.</summary>
    internal static Task<bool> MayCastAsync(
        this IDecisions decisions, Player player, GameContext view, ICard card, Game.EffectCast effect, string question,
        BotIntent intent, string? sourceName, CancellationToken ct = default) =>
        decisions.Ask(
            new YesNo(player, new DecisionContext(DecisionReason.May, question)
            {
                View = view,
                Intent = intent,
                SourceName = sourceName,
                Casting = effect,
                CastCard = card,
            }),
            ct);

    /// <summary>CR 608.2g: "you may cast a spell from your hand", asked as something resolves.</summary>
    internal static Task<ICard?> MayCastFromHandAsync(
        this IDecisions decisions, Player player, GameContext view, Game.EffectCast effect, IReadOnlyList<ICard> candidates,
        BotIntent intent, CancellationToken ct = default)
    {
        var card = HandCard(player, null, candidates, intent, optional: true, otherwise: null);
        return decisions.Ask(card with { Context = card.Context with { View = view, Casting = effect } }, ct);
    }

    /// <summary>CR 401.4 — <paramref name="count"/> cards of the player's hand,
    /// in the order chosen.</summary>
    public static Task<IReadOnlyList<ICard>> OrderFromHandAsync(
        this IDecisions decisions, Player player, IReadOnlyList<ICard> hand, int count, BotIntent intent,
        CancellationToken ct = default) =>
        decisions.Ask(
            new ChooseOrder<ICard>(
                player,
                new DecisionContext(DecisionReason.OrderFromHand) { Intent = intent, Chooser = player },
                hand,
                count),
            ct);

    /// <summary>A permanent that must be chosen.</summary>
    public static async Task<ICard> FromBattlefieldAsync(
        this IDecisions decisions, Player player, IReadOnlyList<ICard> candidates, BotIntent intent,
        CancellationToken ct = default) =>
        (await decisions.Ask(PermanentCard(player, candidates, intent, optional: false), ct).ConfigureAwait(false))!;

    /// <summary>Any number from <paramref name="min"/> to <paramref name="max"/>
    /// of the permanents, to sacrifice (CR 701.21a).</summary>
    public static Task<IReadOnlyList<ICard>> SacrificeSomeAsync(
        this IDecisions decisions, Player player, GameContext? view, IReadOnlyList<ICard> candidates, int min,
        int max, BotIntent intent, CancellationToken ct = default) =>
        decisions.Ask(
            new ChooseSome<ICard>(
                player,
                new DecisionContext(DecisionReason.Sacrifice) { View = view, Intent = intent },
                candidates,
                min,
                max),
            ct);

    /// <summary>A card of a pile that must be chosen.</summary>
    public static async Task<ICard> FromPileAsync(
        this IDecisions decisions, Player player, IReadOnlyList<ICard> candidates, string label, BotIntent intent,
        CancellationToken ct = default) =>
        (await decisions.Ask(PileCard(player, candidates, label, intent, optional: false), ct).ConfigureAwait(false))!;

    /// <summary>"You may": a card of a pile, or none.</summary>
    public static Task<ICard?> MayFromPileAsync(
        this IDecisions decisions, Player player, IReadOnlyList<ICard> candidates, string label, BotIntent intent,
        CancellationToken ct = default) =>
        decisions.Ask(PileCard(player, candidates, label, intent, optional: true), ct);

    /// <summary>One of <paramref name="eligible"/> among the cards revealed.</summary>
    public static Task<ICard?> FromRevealedAsync(
        this IDecisions decisions, Player player, GameContext? view, IReadOnlyList<ICard> revealed,
        IReadOnlyList<ICard> eligible, bool optional, string label, CancellationToken ct = default) =>
        FromRevealedAsync(decisions, player, view, revealed, eligible, optional, label, casting: null, ct);

    internal static Task<ICard?> FromRevealedAsync(
        this IDecisions decisions, Player player, GameContext? view, IReadOnlyList<ICard> revealed,
        IReadOnlyList<ICard> eligible, bool optional, string label, Game.EffectCast? casting, CancellationToken ct) =>
        decisions.Ask(RevealedPick(player, revealed, eligible, optional,
            new DecisionContext(DecisionReason.FromRevealed, label) { View = view, Casting = casting }), ct);

    internal static ChooseOne<ICard> RevealedPick(Player player, IReadOnlyList<ICard> revealed,
        IReadOnlyList<ICard> eligible, bool optional, DecisionContext information) =>
        new(player, information, eligible, optional) { Shown = revealed };

    /// <summary>A card of a pile (a graveyard, the cards outside the game).</summary>
    public static Task<ICard?> FromPileAsync(
        this IDecisions decisions, Player player, IReadOnlyList<ICard> candidates, string label, BotIntent intent,
        bool optional, CancellationToken ct = default) =>
        decisions.Ask(PileCard(player, candidates, label, intent, optional), ct);

    /// <summary>A permanent; <paramref name="optional"/> only for a "you may".
    /// Otherwise one must be chosen and the answer is never null.</summary>
    public static Task<ICard?> FromBattlefieldAsync(
        this IDecisions decisions, Player player, IReadOnlyList<ICard> candidates, BotIntent intent, bool optional,
        CancellationToken ct = default) =>
        decisions.Ask(PermanentCard(player, candidates, intent, optional), ct);

    private static ChooseOne<ICard> HandCard(
        Player player, Player? handOf, IReadOnlyList<ICard> candidates, BotIntent intent, bool optional,
        ICard? otherwise, string prompt = "") =>
        new(
            player,
            new DecisionContext(DecisionReason.FromHand, prompt) { Intent = intent, Chooser = handOf ?? player },
            candidates,
            optional)
        {
            Suggested = otherwise,
        };

    private static ChooseOne<ICard> PermanentCard(
        Player player, IReadOnlyList<ICard> candidates, BotIntent intent, bool optional) =>
        new(
            player,
            new DecisionContext(DecisionReason.FromBattlefield) { Intent = intent, Chooser = player },
            candidates,
            optional);

    internal static ChooseOne<ICard> PileCard(
        Player player, IReadOnlyList<ICard> candidates, string label, BotIntent intent, bool optional) =>
        new(
            player,
            new DecisionContext(DecisionReason.FromPile, label) { Intent = intent, Chooser = player },
            candidates,
            optional);
}

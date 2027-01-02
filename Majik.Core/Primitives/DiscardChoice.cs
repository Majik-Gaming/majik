using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Primitives;

/// <summary>
/// What a discard instruction says about the cards (CR 701.9): how many, and
/// whether the player may stop short, which kind may be chosen, whether the
/// choice is made at all, and whether the player may discard one card of
/// another kind instead.
/// </summary>
/// <param name="Count">How many cards ("discards two cards").</param>
public record DiscardRule(int Count)
{
    /// <summary>"Discards up to <see cref="Count"/> cards": the player may
    /// choose fewer, or none.</summary>
    public bool UpTo { get; init; }

    /// <summary>"Discards a [kind] card": only cards of the kind may be chosen.
    /// Null: any card of the hand.</summary>
    public Func<ICard, bool>? Kind { get; init; }

    /// <summary>"Discards <see cref="Count"/> cards unless they discard a
    /// [kind] card" (Bandit's Talent): the player may discard one card of this
    /// kind instead. Null: no such way out.</summary>
    public Func<ICard, bool>? InsteadKind { get; init; }

    /// <summary>"Discards <see cref="Count"/> cards at random" (CR 701.9b): nobody
    /// chooses; the game's random numbers do.</summary>
    public bool AtRandom { get; init; }

    /// <summary>The discard is paid as a cost ("pay {1} and discard a card"), not
    /// an effect: the event says so (<c>DiscardedEvent.WasCost</c>).</summary>
    public bool AsCost { get; init; }

    /// <summary>A card is drawn for each one discarded, so a bot throws away what it would rather not hold
    /// (<see cref="Players.Agents.DiscardForDrawPolicy"/>).</summary>
    public bool Redraws { get; init; }

    /// <summary>The wording a person sees.</summary>
    public string? Prompt { get; init; }

    internal sealed record WithReceipt(int Count, List<DiscardReceipt> Receipt) : DiscardRule(Count);
    internal sealed record ForReflexive(int Count, EffectDef.WhenYouDo Frame, ICard Source) : DiscardRule(Count);
    internal bool PickTogether { get; init; }
    internal ICard? DiscardSource { get; init; }

    /// <summary>The wording of the question of <see cref="InsteadKind"/>.</summary>
    public string? InsteadPrompt { get; init; }
}

/// <summary>
/// CR 701.9 — "discard a card", as an instruction: the one way an effect makes
/// players discard. Whoever discards chooses the cards from their hand
/// (CR 701.9a) unless the instruction says otherwise: at random
/// (<see cref="DiscardRule.AtRandom"/>, CR 701.9b) or with another way out
/// (<see cref="DiscardRule.InsteadKind"/>, "unless they discard a land card").
/// Every choice is a question to the discarding player's seat on the decisions
/// channel, in a person's game and a bot's alike; no discard takes a card of
/// the hand without asking (<c>DiscardChoiceGuardTests</c>).
///
/// <para>With several players (CR 101.4) they choose in APNAP order, each
/// knowing nothing of the others' hidden choices, and the chosen cards are
/// discarded together; a player asks about a card only when there is a choice:
/// a hand with no more cards than they must discard discards them all unasked.
/// Each card goes through <see cref="Fx.DiscardCard"/>, the one move of a
/// discard, so madness, "whenever you discard" and replacement effects see
/// it.</para>
///
/// <para>The cards one instruction discards leave their hands as one
/// simultaneous move (CR 603.2c, 603.10a; <c>ZoneService.Simultaneously</c>),
/// and each is announced as discarded after all of them have left.</para>
/// </summary>
public static partial class DiscardChoice
{
    /// <summary>
    /// The question that asks <paramref name="player"/> which card of their hand to
    /// discard (CR 701.9a), among <paramref name="options"/> (the hand when
    /// null). Null with nothing to choose from. <paramref name="optional"/>: the
    /// player may choose none.
    /// </summary>
    public static ChooseOne<ICard>? Decision(
        ResolutionContext rc,
        Player player,
        string? prompt = null,
        IReadOnlyList<ICard>? options = null,
        bool optional = false,
        ICard? suggested = null,
        BotIntent intent = BotIntent.Discard)
    {
        ArgumentNullException.ThrowIfNull(rc);
        ArgumentNullException.ThrowIfNull(player);
        var cards = options ?? player.Zones.Hand.GetCards().ToList();
        if (cards.Count == 0) return null;
        return new ChooseOne<ICard>(
            player,
            new DecisionContext(DecisionReason.FromHand, prompt ?? "Choose a card to discard")
            {
                View = rc.Game?.AsSeenBy(player),
                Intent = intent,
            },
            cards,
            optional)
        {
            Suggested = suggested,
        };
    }

    private static string PromptFor(int count) =>
        count == 1 ? "Choose a card to discard" : $"Choose a card to discard ({count} to go)";

    private sealed class FrozenHand(Player player, DiscardRule rule)
    {
        private readonly Dictionary<ICard, ObjectRef?> _cards = player.Zones.Hand.GetCards()
            .Where(card => card.Zone == ZoneType.Hand && (rule.Kind is null || rule.Kind(card)))
            .ToDictionary(card => card, card => (card as Card)?.Ref, (IEqualityComparer<ICard>)ReferenceEqualityComparer.Instance);

        internal bool StillHolds(ICard card) => ReferenceEquals(card.Owner, player) && card.Zone == ZoneType.Hand
            && _cards.TryGetValue(card, out var expected) && (card as Card)?.Ref == expected;

        internal List<ICard> Eligible() => _cards.Keys.Where(StillHolds).ToList();
    }

    /// <summary>
    /// CR 701.9, 101.4 — each of <paramref name="players"/> discards as
    /// <paramref name="rule"/> says: they choose (or the game's random numbers
    /// do) in APNAP order, and then the cards are discarded together. A player
    /// with no card to discard discards nothing. Returns what was discarded, by
    /// whom, in the order the players chose.
    /// </summary>
    /// <param name="through">How to ask, where the caller says (a test seat);
    /// null: the resolution's channel.</param>
    public static async Task<IReadOnlyList<Answered<ICard>>> EachAsync(
        ResolutionContext rc,
        IEnumerable<Player> players,
        DiscardRule rule,
        IEventBus? eventBus = null,
        IDecisions? through = null)
    {
        ArgumentNullException.ThrowIfNull(rc);
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(rule);
        var discarding = players.Where(static p => p is { HasLost: false }).ToList();
        var chosen = new List<Answered<ICard>>();
        if (rule.Count <= 0 || discarding.Count == 0) return chosen;

        var view = rc.Game;
        var ordered = ApnapOrdering.By(discarding, static seat => seat, view?.AllPlayers ?? discarding, view?.ActivePlayer).ToList();
        var hands = new Dictionary<Player, FrozenHand>(ReferenceEqualityComparer.Instance);
        foreach (var player in ordered) hands.TryAdd(player, new FrozenHand(player, rule));

        IReadOnlyList<Answered<ICard>> Complete() => Carry(chosen, ResolvingGame.EventBus(rc, eventBus), rule.AsCost,
            rule.DiscardSource, (rule as DiscardRule.WithReceipt)?.Receipt, hands);

        if (rule.AtRandom)
        {
            foreach (var player in ordered)
                PickAtRandom(player, hands[player].Eligible(), rule.Count, chosen, rule.PickTogether);
            return Complete();
        }

        if (rule.PickTogether && rule.Count > 1 && rule.InsteadKind is null)
        {
            var answers = await EachPlayer.ChooseAsync<IReadOnlyList<ICard>>(rc, ordered, (seat, _) =>
            {
                var eligible = hands[seat].Eligible();
                if (eligible.Count == 0 || !rule.UpTo && eligible.Count <= rule.Count) return null;
                var max = Math.Min(rule.Count, eligible.Count);
                var context = new DecisionContext(DecisionReason.FromHand, rule.Prompt
                    ?? (rule.UpTo ? $"Choose up to {max} cards to discard" : $"Choose {max} cards to discard"))
                {
                    View = rc.Game?.AsSeenBy(seat),
                    Intent = rule.Redraws ? BotIntent.Discard | BotIntent.Draw : BotIntent.Discard,
                };
                return new ChooseSome<ICard>(seat, context, eligible, rule.UpTo ? 0 : max, max);
            }, through).ConfigureAwait(false);
            var byPlayer = answers.ToDictionary(answer => answer.Player, answer => answer.Answer);
            foreach (var player in ordered)
            {
                if (player.HasLost) continue;
                if (!byPlayer.TryGetValue(player, out var picks))
                {
                    picks = hands[player].Eligible();
                    if (rule.UpTo || picks.Count > rule.Count) continue;
                }
                foreach (var card in picks)
                    chosen.Add(new Answered<ICard>(player, card));
            }
            return Complete();
        }

        var instead = await OfferAlternative(rc, ordered, hands, rule, through).ConfigureAwait(false);
        // CR 101.4: a player makes all of their choices before the next player in turn order starts.
        // They stay hidden (CR 101.4a) and nothing leaves a hand until every player has chosen.
        foreach (var player in ordered)
        {
            if (player.HasLost) continue;
            if (instead?.TryGetValue(player, out var other) == true)
            {
                chosen.Add(new Answered<ICard>(player, other));
                continue;
            }
            var eligible = hands[player].Eligible();
            // No choice where every eligible card must go (CR 609.3): not asked.
            if (!rule.UpTo && eligible.Count <= rule.Count)
            {
                foreach (var card in eligible) chosen.Add(new Answered<ICard>(player, card));
                continue;
            }
            var picked = new List<ICard>();
            for (var round = 0; round < rule.Count && !player.HasLost; round++)
            {
                var answers = await EachPlayer.ChooseAsync<ICard?>(rc, [player], (seat, _) =>
                {
                    var remaining = eligible.Where(c => hands[seat].StillHolds(c) && !picked.Contains(c)).ToList();
                    if (remaining.Count == 0) return null;
                    IReadOnlyList<ICard> options = rule is DiscardRule.WithReceipt
                        ? new Players.Agents.BotPolicies.CreatureActionChoices.Discards(remaining) : remaining;
                    if (rule is DiscardRule.ForReflexive(var _, var reflexive, var source) && rc.Game is { } game)
                        options = new DiscardReflexivePolicy.Choices(remaining, reflexive.Condition,
                            DiscardReflexivePolicy.Reward(reflexive, game, seat, source));
                    return Decision(
                        rc, seat, rule.Prompt ?? PromptFor(rule.Count - round), options, optional: rule.UpTo,
                        intent: rule.Redraws ? BotIntent.Discard | BotIntent.Draw : BotIntent.Discard);
                },
                through).ConfigureAwait(false);
                if (answers.Count == 0 || answers[0].Answer is not { } pick) break;
                picked.Add(pick);
            }
            foreach (var card in picked) chosen.Add(new Answered<ICard>(player, card));
        }
        return Complete();
    }

    /// <summary>CR 701.9b, 601.2h. Pay the random part of a cast from the hand after other payments.</summary>
    internal static void AtRandomAsCost(Player player, List<ICard> eligible, int count, ICard? source)
    {
        List<Answered<ICard>> chosen = [];
        PickAtRandom(player, eligible, count, chosen);
        Carry(chosen, player.Bus, asCost: true, source);
    }

    private static void PickAtRandom(Player player, List<ICard> hand, int count, List<Answered<ICard>> chosen,
        bool swap = false)
    {
        var random = Majik.Core.Random.GameRandomRegistry.ForChoice(player);
        for (var i = 0; i < count && hand.Count > 0; i++)
        {
            var index = random.Next(hand.Count);
            chosen.Add(new Answered<ICard>(player, hand[index]));
            // Existing casts and costs retain their seeded choice order.
            if (swap)
            {
                hand[index] = hand[^1];
                index = hand.Count - 1;
            }
            hand.RemoveAt(index);
        }
    }

    /// <summary>
    /// CR 701.9 — discards with nothing to choose: a whole hand, or every card
    /// with a chosen name. The cards still in a hand are discarded together,
    /// each by its owner. Returns how many were discarded.
    /// </summary>
    public static int Together(
        IEnumerable<ICard> cards, bool asCost = false, IEventBus? eventBus = null, ICard? source = null)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var held = cards.Where(static c => c.Zone == ZoneType.Hand && c.Owner is not null)
            .Select(static c => new Answered<ICard>(c.Owner!, c))
            .ToList();
        if (held.Count == 0) return 0;
        return Carry(held, eventBus, asCost, source).Count;
    }

    /// <summary>
    /// CR 701.9 — <paramref name="player"/> discards as <paramref name="rule"/> says.
    /// Returns the cards discarded, in the order they were chosen.
    /// </summary>
    public static async Task<IReadOnlyList<ICard>> DiscardAsync(
        ResolutionContext rc,
        Player player,
        DiscardRule rule,
        IEventBus? eventBus = null,
        IDecisions? through = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var discarded = await EachAsync(rc, new[] { player }, rule, eventBus, through).ConfigureAwait(false);
        return discarded.Select(static d => d.Answer).ToList();
    }

    /// <summary>CR 701.9c. The discard and the characteristics known as it happened.</summary>
    internal static async Task<IReadOnlyList<DiscardReceipt>> DiscardWithReceiptAsync(
        ResolutionContext context, Player player, int count)
    {
        List<DiscardReceipt> receipt = [];
        await EachAsync(context, [player], new DiscardRule.WithReceipt(count, receipt)).ConfigureAwait(false);
        return receipt;
    }

    /// <summary><see cref="DiscardAsync(ResolutionContext, Player, DiscardRule, IEventBus?, IDecisions?)"/>
    /// of <paramref name="count"/> cards the player chooses.</summary>
    public static Task<IReadOnlyList<ICard>> DiscardAsync(
        ResolutionContext rc, Player player, int count, IEventBus? eventBus = null, IDecisions? through = null) =>
        DiscardAsync(rc, player, new DiscardRule(count), eventBus, through);

    /// <summary>
    /// CR 101.4 — carries out the discards chosen, every choice made before the
    /// first card leaves (each through <see cref="Fx.DiscardCard"/>, which
    /// resolves madness and replacements card by card), and all of them as one
    /// simultaneous move (CR 603.2c). Nothing is asked inside it. Cards that left
    /// the hand since they were chosen are not discarded.
    /// </summary>
    private static IReadOnlyList<Answered<ICard>> Carry(
        List<Answered<ICard>> chosen, IEventBus? bus, bool asCost, ICard? source = null, List<DiscardReceipt>? receipt = null,
        Dictionary<Player, FrozenHand>? hands = null)
    {
        var tried = receipt is null ? new List<Answered<ICard>>() : null;
        if (chosen.Count == 0) return tried ?? [];
        using (ZoneService.SimultaneouslyIn(chosen.Select(static c => c.Player).Distinct()))
        {
            foreach (var (player, card) in chosen)
            {
                if (player.HasLost || card.Zone != ZoneType.Hand || hands is not null && !hands[player].StillHolds(card)) continue;
                Fx.DiscardCard(player, card, wasCost: asCost, bus, forCycling: false, source, receipt);
                tried?.Add(new Answered<ICard>(player, card));
            }
        }

        if (receipt is not null)
            return [.. receipt.Select(static entry => new Answered<ICard>(entry.Discard.Player, entry.Discard.Card))];

        // CR 614.6 — a discard a replacement turned into nothing leaves the card in hand. The cards have moved
        // once the scope above has closed, unless a wider one still holds them.
        return tried!.Where(static d => d.Answer.Zone != ZoneType.Hand
            || ZoneServiceRegistry.Get(d.Player)?.IsMovingSimultaneously == true).ToList();
    }
}

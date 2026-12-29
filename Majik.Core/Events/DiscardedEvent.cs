using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>
/// CR 603.2c, 603.10 — the cards discarded at the same time (one instruction, one cleanup trim): one event of
/// the rules, announced as one <see cref="DiscardedEvent"/> per card, each carrying this object. A lone
/// discard is a batch of one. All of it is known before the first of them is published.
/// </summary>
public sealed class SimultaneousDiscards
{
    private HashSet<(ITriggeredAbility, Player?)>? _fired;

    internal SimultaneousDiscards(IReadOnlyList<DiscardedEvent> discards)
    {
        Discards = discards;
        for (var i = 0; i < discards.Count; i++) discards[i].Together = this;
    }

    /// <summary>Every discard of the event, in the order they are announced.</summary>
    public IReadOnlyList<DiscardedEvent> Discards { get; }

    /// <summary>The discards of <paramref name="player"/> in this event.</summary>
    public IEnumerable<DiscardedEvent> Of(Player player)
    {
        for (var i = 0; i < Discards.Count; i++)
            if (ReferenceEquals(Discards[i].Player, player)) yield return Discards[i];
    }

    // CR 603.2c. A "one or more" ability fires once for this event: once for each discarding player
    // ("you", "a player"), or once in all when <paramref name="discarder"/> is null ("one or more players").
    internal bool FirstOccurrenceOf(ITriggeredAbility ability, Player? discarder) =>
        (_fired ??= []).Add((ability, discarder));
}

/// <summary>One card discarded and not yet announced: what <see cref="Primitives.Fx.DiscardCard"/> was told,
/// read once the card has moved.</summary>
internal readonly record struct PendingDiscard(
    Player Player, ICard Card, bool WasCost, IEventBus? Bus, bool ForCycling, ICard? Source);

/// <summary>CR 701.9c. The public facts established before discard events are published.</summary>
internal readonly record struct DiscardReceipt(DiscardedEvent Discard, bool KnownNonland);

/// <summary>The discards of one open simultaneous move (CR 603.2c): collected as each is made, and announced
/// together once every card has moved.</summary>
internal sealed class DiscardBatchBuilder
{
    private sealed class WithReceipts(IEnumerable<PendingDiscard> pending) : List<PendingDiscard>(pending)
    {
        internal Dictionary<int, List<DiscardReceipt>> ByPosition { get; } = [];
    }

    private List<PendingDiscard> _pending = [];

    public void Add(PendingDiscard discard, List<DiscardReceipt>? receipt)
    {
        // Only a batch with a receipt needs storage for the result.
        if (receipt is not null)
        {
            if (_pending is not WithReceipts) _pending = new WithReceipts(_pending);
            ((WithReceipts)_pending).ByPosition.Add(_pending.Count, receipt);
        }
        _pending.Add(discard);
    }

    public void Publish()
    {
        // CR 614.6 — a discard replaced by nothing is not part of the event.
        var made = new List<DiscardedEvent>(_pending.Count);
        var buses = new List<IEventBus?>(_pending.Count);
        var receipts = (_pending as WithReceipts)?.ByPosition;
        for (var i = 0; i < _pending.Count; i++)
        {
            var discard = _pending[i];
            if (Primitives.Fx.Settle(discard, receipts?.GetValueOrDefault(i)) is not { } discarded) continue;
            made.Add(discarded);
            buses.Add(discard.Bus);
        }
        if (made.Count == 0) return;
        _ = new SimultaneousDiscards(made);
        for (var i = 0; i < made.Count; i++) buses[i]?.Publish(made[i]);
    }
}

/// <summary>
/// CR 701.9a — event fired the moment a player <b>discards</b> a card (the
/// card moves from that player's hand to their graveyard as a discard, or to
/// exile when a replacement or madness sends it there, CR 614.1a, 702.35a).
/// Published AFTER every move of the same discard event completes (CR 603.10), mirroring the
/// <see cref="PermanentSacrificedEvent"/> / <see cref="SurveilEvent"/>
/// post-resolve posture.
///
/// <para>
/// This is the dedicated discard-detection surface that "Whenever you
/// discard a card, …" / "When you discard ~, …" triggers (Flameblade Adept,
/// Horror of the Broken Lands, Curator of Mysteries, the broader madness /
/// hellbent payoff family) subscribe to. Unlike a raw
/// <see cref="CardMovedEvent"/> Hand → Graveyard condition — which can't
/// distinguish a discard from any other hand→graveyard move (a sacrificed
/// card revealed from hand, a "put into graveyard" effect, …) — this event
/// fires ONLY on a real discard and carries enough context to filter
/// correctly:
/// <list type="bullet">
///   <item><see cref="Player"/> — the discarding player (CR 701.9a), so a
///     "Whenever <b>you</b> discard …" clause can scope to its own
///     controller (CR 109.5).</item>
///   <item><see cref="Card"/> — the discarded card (already in the
///     graveyard), so card-specific predicates ("discard a creature card",
///     "discard a land card") can inspect its printed types and so madness
///     can read the just-discarded card.</item>
///   <item><see cref="WasCost"/> — whether the discard was paid as a cost
///     (a discard cost / additional cost / "discard this card" activation)
///     versus performed by an effect or the cleanup-step max-hand-size
///     trim. A few triggers care about the distinction; most do not.</item>
/// </list>
/// </para>
///
/// <para>
/// Published by the central discard chokepoint
/// <see cref="Majik.Core.Primitives.Fx.DiscardCard"/> (which every real
/// discard route funnels through: discard effects via
/// <see cref="Majik.Core.Primitives.DiscardChoice"/>, the discard-cost surface
/// in <c>Majik.Core/Costs/</c>, and the cleanup-step trim in
/// <c>CleanupStep.DiscardToHandSize</c>). The bus is looked up best-effort
/// via <see cref="EventBusRegistry.Get(Player?)"/> — no publish if none is
/// registered (direct-construction unit tests).
/// </para>
/// </summary>
public class DiscardedEvent : GameEvent
{
    public ICard? Source { get; init; }

    private SimultaneousDiscards? _together;

    /// <summary>The discards this one was made with (CR 603.2c); itself alone for a lone discard. Complete
    /// before the event is published.</summary>
    public SimultaneousDiscards Together
    {
        get => _together ?? new SimultaneousDiscards([this]);
        internal set => _together = value;
    }

    /// <summary>The player who discarded the card (CR 701.9a). The
    /// triggering player a "whenever you discard …" clause scopes against
    /// (CR 109.5).</summary>
    public Player Player { get; }

    /// <summary>The card that was discarded, whose move has already been processed (CR 701.9a).</summary>
    public ICard Card { get; }

    /// <summary>The object the discard made, even if a later event moves the card again (CR 400.7).</summary>
    internal ObjectRef? DiscardedObject { get; }

    /// <summary>Whether the discard was paid as a cost (discard cost,
    /// additional cost, or "discard this card" activation) rather than
    /// performed by an effect / the cleanup-step max-hand-size trim. Most
    /// triggers ignore this; it is carried for the few that distinguish
    /// (and for madness, which only applies to cost/effect discards, not
    /// the cleanup trim — CR 702.35).</summary>
    public bool WasCost { get; }

    /// <summary>
    /// CR 702.29d — the card was discarded to pay a cycling cost (the player
    /// cycled it). A <see cref="CardCycledEvent"/> is published for the same
    /// act, so a "whenever you cycle or discard a card" ability that listens to
    /// both counts it once by skipping this flag on its discard leg.
    /// </summary>
    public bool ForCycling { get; init; }

    public DiscardedEvent(Player player, ICard card, bool wasCost)
        : base()
    {
        Player = player ?? throw new ArgumentNullException(nameof(player));
        Card = card ?? throw new ArgumentNullException(nameof(card));
        DiscardedObject = (card as Card)?.Ref;
        WasCost = wasCost;
    }
}

using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Game;

public sealed partial class Game
{
    // One bit per original seat in Players (the driver's round-robin order).
    // Both the index and the requirement pairs are made on first use.
    private sealed class GoadIndex(int seats)
    {
        internal readonly GoadSeat?[] Seats = new GoadSeat?[seats];
        internal Dictionary<ObjectRef, TrackedObject>? Conditional;
        internal bool Restoring;
    }

    private GoadIndex? _goadIndex;
    private GoadSeat?[]? GoadSeats => _goadIndex?.Seats;
    private Dictionary<ObjectRef, TrackedObject>? ConditionalGoads => _goadIndex?.Conditional;

    /// <summary>CR 701.15 â€” goad this creature until the goader's next turn.
    /// A second goad from the same seat adds nothing and does not refresh it.</summary>
    internal bool Goad(Player goader, Permanent creature) =>
        Goad(goader, creature, DurationDef.UntilYourNextTurn);

    internal bool Goad(Player goader, Permanent creature, DurationDef duration, ICard? source = null,
        Player? namedPlayer = null, ResolutionContext? resolution = null)
    {
        var seat = GoadSeatIndex(goader);
        if (seat < 0 || goader.HasLost || creature.Controller?.Game != this
            || creature.Zone != ZoneType.Battlefield || !creature.IsEffectivelyCreature())
            return false;

        var bit = 1u << seat;
        if ((GoadersOf(creature) & bit) != 0) return false;

        var status = creature.LiveState;
        var tracked = TrackedObject.Of(creature)!;
        if (duration == DurationDef.UntilYourNextTurn)
        {
            status.OrdinaryGoaders |= bit;
            EnsureGoadSeat(seat).Ordinary[tracked.Ref] = tracked;
            return true;
        }
        if (duration is DurationDef.Conditional condition)
        {
            var binding = new BoundDuration(condition, source, creature, goader, namedPlayer);
            if (!binding.CanStart(Services.Effects, resolution)) return false;
            status.ConditionalGoads = status.ConditionalGoads.Add(new(seat, binding));
        }
        else if (duration != DurationDef.Indefinite)
            throw new ArgumentException("Unsupported resolved goad duration.", nameof(duration));

        status.LastingGoaders |= bit;
        (EnsureGoadSeat(seat).Lasting ??= []).Add(tracked.Ref);
        if (duration is DurationDef.Conditional) TrackConditionalGoad(tracked);
        return true;
    }

    internal static uint GoadersOf(Permanent creature) =>
        creature.ExistingPermanentState is { } status ? status.OrdinaryGoaders | status.LastingGoaders : 0;

    internal bool RemoveResolvedGoads(Permanent creature)
    {
        if (creature.Zone != ZoneType.Battlefield || creature.Controller?.Game != this || GoadersOf(creature) == 0)
            return false;
        ForgetGoadedObject(creature.Ref);
        var status = creature.LiveState;
        status.OrdinaryGoaders = status.LastingGoaders = 0;
        status.ConditionalGoads = [];
        return true;
    }

    private int GoadSeatIndex(Player player)
    {
        for (var i = 0; i < Players.Count; i++)
            if (ReferenceEquals(Players[i], player)) return i;
        return -1;
    }

    private GoadSeat EnsureGoadSeat(int index)
    {
        if (GoadSeats is null)
        {
            _goadIndex = new GoadIndex(Players.Count);
            Services.EventBus.Subscribe<CardMovedEvent>(PruneSingleGoad);
            Services.EventBus.Subscribe<CardsMovedTogetherEvent>(PruneGoadBatch);
            Services.Zones.MoveTakenBack += RestoreGoadIndex;
        }

        if (GoadSeats![index] is not { } seat)
        {
            var goader = Players[index];
            var bit = 1u << index;
            seat = new GoadSeat(
                new AttackRequirement((attacker, _) => (GoadersOf(attacker) & bit) != 0),
                new AttackRequirement((attacker, defender) => defender is Player player
                    && !ReferenceEquals(player, goader) && (GoadersOf(attacker) & bit) != 0));
            GoadSeats[index] = seat;
            Services.AttackRestrictions.Register(seat.Attack);
            Services.AttackRestrictions.Register(seat.OtherPlayer);
        }

        return seat;
    }

    private void TrackConditionalGoad(TrackedObject tracked)
    {
        (_goadIndex!.Conditional ??= [])[tracked.Ref] = tracked;
        Services.Effects.OnDurationCheckpoint = EndFailedGoadDurations;
    }

    private void EndFailedGoadDurations()
    {
        if (_goadIndex?.Restoring == true || ConditionalGoads is null) return;
        foreach (var tracked in ConditionalGoads.Values)
        {
            // A departed object's old state still belongs to its last-known
            // view. The move event removes its registrations.
            if (tracked.Current is not Permanent { Zone: ZoneType.Battlefield } creature) continue;
            var status = creature.LiveState;
            for (var i = status.ConditionalGoads.Length - 1; i >= 0; i--)
            {
                var (seat, duration) = status.ConditionalGoads[i];
                if (duration.Holds(Services.Effects)) continue;
                status.ConditionalGoads = status.ConditionalGoads.RemoveAt(i);
                status.LastingGoaders &= ~(1u << seat);
                var registered = GoadSeats![seat]!;
                registered.Lasting!.Remove(tracked.Ref);
                DropEmptyGoadSeat(seat, registered);
            }
            if (status.ConditionalGoads.IsEmpty) ForgetConditionalGoad(tracked.Ref);
        }
    }

    private void ForgetConditionalGoad(ObjectRef reference)
    {
        if (ConditionalGoads?.Remove(reference) == true && ConditionalGoads.Count == 0)
            Services.Effects.OnDurationCheckpoint = null;
    }

    /// <summary>CR 701.15a, 800.4m â€” called at the boundary of the goader's next
    /// turn, including the boundary where a departed seat's turn would begin.</summary>
    internal void ExpireGoads(Player goader)
    {
        if (GoadSeats is null) return;
        var index = GoadSeatIndex(goader);
        if (index < 0 || GoadSeats[index] is not { } seat) return;

        var keep = ~(1u << index);
        foreach (var tracked in seat.Ordinary.Values)
            if (tracked.Current is Permanent { Zone: ZoneType.Battlefield } creature)
                creature.LiveState.OrdinaryGoaders &= keep;

        seat.Ordinary.Clear();
        DropEmptyGoadSeat(index, seat);
    }

    private void DropEmptyGoadSeat(int index, GoadSeat seat)
    {
        if (seat.Ordinary.Count != 0 || seat.Lasting is { Count: > 0 }) return;
        Services.AttackRestrictions.Unregister(seat.Attack);
        Services.AttackRestrictions.Unregister(seat.OtherPlayer);
        GoadSeats![index] = null;
    }

    private void PruneSingleGoad(CardMovedEvent move)
    {
        if (move.Simultaneous is null) PruneGoad(move);
    }

    private void PruneGoadBatch(CardsMovedTogetherEvent batch)
    {
        foreach (var move in batch.Moves.Moves) PruneGoad(move);
    }

    private void PruneGoad(CardMovedEvent move)
    {
        // CR 400.7 â€” the old mask is still in last known state. Prune its
        // index entry without touching the next object of the same card.
        if (move.Departed is not { Zone: ZoneType.Battlefield, Status: { } status } departed
            || (status.OrdinaryGoaders | status.LastingGoaders) == 0)
            return;

        ForgetGoadedObject(departed.Ref);
    }

    private void ForgetGoadedObject(ObjectRef reference)
    {
        ForgetConditionalGoad(reference);
        for (var i = 0; i < GoadSeats!.Length; i++)
        {
            if (GoadSeats[i] is not { } seat) continue;
            seat.Ordinary.Remove(reference);
            seat.Lasting?.Remove(reference);
            DropEmptyGoadSeat(i, seat);
        }
    }

    private void RestoreGoadIndex(ICard card)
    {
        // CR 732.1 â€” the rollback restored the original object's mask, so the
        // index must again name that object.
        if (card is not Permanent { Zone: ZoneType.Battlefield } creature) return;
        if (GoadersOf(creature) == 0) return;

        var status = creature.LiveState;
        var tracked = TrackedObject.Of(creature)!;
        for (var i = 0; i < Players.Count; i++)
        {
            var bit = 1u << i;
            if ((status.OrdinaryGoaders & bit) != 0) EnsureGoadSeat(i).Ordinary[tracked.Ref] = tracked;
            if ((status.LastingGoaders & bit) != 0) (EnsureGoadSeat(i).Lasting ??= []).Add(tracked.Ref);
        }
        if (!status.ConditionalGoads.IsEmpty) TrackConditionalGoad(tracked);
    }

    // CR 732.1 — keep duration checkpoints from observing a partially restored
    // board. The object snapshots restore the bindings as well as the masks.
    internal void BeginGoadReversal()
    {
        if (_goadIndex?.Conditional is not null) _goadIndex.Restoring = true;
    }

    internal void EndGoadReversal(IEnumerable<Card.ObjectBefore> originals)
    {
        if (_goadIndex?.Restoring != true) return;
        foreach (var original in originals)
            if (original.Card.ExistingPermanentState is { ConditionalGoads.IsEmpty: false })
                RestoreGoadIndex(original.Card);
        _goadIndex.Restoring = false;
        EndFailedGoadDurations();
    }

    /// <summary>CR 708.8 â€” the object is the same after the face-down stand-in
    /// is replaced. Point the expiry index at its current representation.</summary>
    internal void RebindGoadedObject(Permanent creature) => RestoreGoadIndex(creature);

    internal void RestoreGoadsFrom(Game source, ClonedGame state)
    {
        if (source.GoadSeats is not { } seats || !Array.Exists(seats, static seat => seat is not null)) return;

        // CopyFor preserves the mask. Translate seat bits via the copy's player
        // map before rebuilding its index and predicates from that copied state.
        var newSeats = source.Players.Select(p =>
            state.PlayerMap.TryGetValue(p, out var player) ? GoadSeatIndex(player) : -1).ToArray();

        foreach (var card in state.CardMap.Values)
        {
            if (card is not Permanent { Zone: ZoneType.Battlefield } creature) continue;
            if (GoadersOf(creature) == 0) continue;
            var status = creature.LiveState;
            status.OrdinaryGoaders = Remap(status.OrdinaryGoaders);
            status.LastingGoaders = Remap(status.LastingGoaders);
            if (!status.ConditionalGoads.IsEmpty)
                status.ConditionalGoads = [.. status.ConditionalGoads.Where(g => newSeats[g.Seat] >= 0)
                    .Select(g => new ConditionalGoad(newSeats[g.Seat],
                        g.Duration.CopyFor(c => state.CardMap[c.InstanceId], state.PlayerMap)))];
            RestoreGoadIndex(creature);
        }

        uint Remap(uint goaders)
        {
            uint mapped = 0;
            for (var i = 0; i < newSeats.Length; i++)
                if (newSeats[i] >= 0 && (goaders & (1u << i)) != 0) mapped |= 1u << newSeats[i];
            return mapped;
        }
    }

    private sealed record GoadSeat(AttackRequirement Attack, AttackRequirement OtherPlayer)
    {
        internal Dictionary<ObjectRef, TrackedObject> Ordinary { get; } = new();
        internal HashSet<ObjectRef>? Lasting { get; set; }
    }
}

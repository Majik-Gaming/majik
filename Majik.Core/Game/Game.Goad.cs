using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Game;

public sealed partial class Game
{
    // One bit per original seat in Players (the driver's round-robin order).
    // Both the index and the requirement pairs are made on first use.
    private GoadSeat?[]? _goadSeats;

    /// <summary>CR 701.15 â€” goad this creature until the goader's next turn.
    /// A second goad from the same seat adds nothing and does not refresh it.</summary>
    internal bool Goad(Player goader, Permanent creature)
    {
        var seat = GoadSeatIndex(goader);
        if (seat < 0 || goader.HasLost || creature.Controller?.Game != this
            || creature.Zone != ZoneType.Battlefield || !creature.IsEffectivelyCreature())
            return false;

        var status = creature.LiveState;
        var bit = 1u << seat;
        if ((status.OrdinaryGoaders & bit) != 0) return false;

        status.OrdinaryGoaders |= bit;
        TrackGoad(seat, TrackedObject.Of(creature)!);
        return true;
    }

    internal static uint GoadersOf(Permanent creature) => creature.ExistingPermanentState?.OrdinaryGoaders ?? 0;

    private int GoadSeatIndex(Player player)
    {
        for (var i = 0; i < Players.Count; i++)
            if (ReferenceEquals(Players[i], player)) return i;
        return -1;
    }

    private void TrackGoad(int index, TrackedObject tracked)
    {
        if (_goadSeats is null)
        {
            _goadSeats = new GoadSeat?[Players.Count];
            Services.EventBus.Subscribe<CardMovedEvent>(PruneSingleGoad);
            Services.EventBus.Subscribe<CardsMovedTogetherEvent>(PruneGoadBatch);
            Services.Zones.MoveTakenBack += RestoreGoadIndex;
        }

        if (_goadSeats[index] is not { } seat)
        {
            var goader = Players[index];
            var bit = 1u << index;
            seat = new GoadSeat(
                new AttackRequirement((attacker, _) => (GoadersOf(attacker) & bit) != 0),
                new AttackRequirement((attacker, defender) => defender is Player player
                    && !ReferenceEquals(player, goader) && (GoadersOf(attacker) & bit) != 0));
            _goadSeats[index] = seat;
            Services.AttackRestrictions.Register(seat.Attack);
            Services.AttackRestrictions.Register(seat.OtherPlayer);
        }

        seat.Objects[tracked.Ref] = tracked;
    }

    /// <summary>CR 701.15a, 800.4m â€” called at the boundary of the goader's next
    /// turn, including the boundary where a departed seat's turn would begin.</summary>
    internal void ExpireGoads(Player goader)
    {
        if (_goadSeats is null) return;
        var index = GoadSeatIndex(goader);
        if (index < 0 || _goadSeats[index] is not { } seat) return;

        var keep = ~(1u << index);
        foreach (var tracked in seat.Objects.Values)
            if (tracked.Current is Permanent { Zone: ZoneType.Battlefield } creature)
                creature.LiveState.OrdinaryGoaders &= keep;

        DropGoadSeat(index, seat);
    }

    private void DropGoadSeat(int index, GoadSeat seat)
    {
        Services.AttackRestrictions.Unregister(seat.Attack);
        Services.AttackRestrictions.Unregister(seat.OtherPlayer);
        _goadSeats![index] = null;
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
        if (move.Departed is not { Zone: ZoneType.Battlefield, Status.OrdinaryGoaders: not 0 } departed)
            return;

        for (var i = 0; i < _goadSeats!.Length; i++)
            if (_goadSeats[i] is { } seat && seat.Objects.Remove(departed.Ref) && seat.Objects.Count == 0)
                DropGoadSeat(i, seat);
    }

    private void RestoreGoadIndex(ICard card)
    {
        // CR 732.1 â€” the rollback restored the original object's mask, so the
        // index must again name that object.
        if (card is not Permanent { Zone: ZoneType.Battlefield } creature) return;
        var goaders = GoadersOf(creature);
        if (goaders == 0) return;

        var tracked = TrackedObject.Of(creature)!;
        for (var i = 0; i < Players.Count; i++)
            if ((goaders & (1u << i)) != 0)
                TrackGoad(i, tracked);
    }

    /// <summary>CR 708.8 â€” the object is the same after the face-down stand-in
    /// is replaced. Point the expiry index at its current representation.</summary>
    internal void RebindGoadedObject(Permanent creature) => RestoreGoadIndex(creature);

    internal void RestoreGoadsFrom(Game source, ClonedGame state)
    {
        if (source._goadSeats is not { } seats || !Array.Exists(seats, static seat => seat is not null)) return;

        // CopyFor preserves the mask. Translate seat bits via the copy's player
        // map before rebuilding its index and predicates from that copied state.
        var newBits = new uint[source.Players.Count];
        for (var i = 0; i < newBits.Length; i++)
            if (state.PlayerMap.TryGetValue(source.Players[i], out var player))
                newBits[i] = 1u << GoadSeatIndex(player);

        foreach (var card in state.CardMap.Values)
        {
            if (card is not Permanent { Zone: ZoneType.Battlefield } creature) continue;
            var goaders = GoadersOf(creature);
            if (goaders == 0) continue;
            uint mapped = 0;
            for (var i = 0; i < newBits.Length; i++)
                if ((goaders & (1u << i)) != 0) mapped |= newBits[i];

            creature.LiveState.OrdinaryGoaders = mapped;
            RestoreGoadIndex(creature);
        }
    }

    private sealed record GoadSeat(AttackRequirement Attack, AttackRequirement OtherPlayer)
    {
        internal Dictionary<ObjectRef, TrackedObject> Objects { get; } = new();
    }
}

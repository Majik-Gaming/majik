using System.Numerics;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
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
        internal bool WatchesResolved;
    }

    private GoadIndex? _goadIndex;
    private GoadSeat?[]? GoadSeats => _goadIndex?.Seats;
    private Dictionary<ObjectRef, TrackedObject>? ConditionalGoads => _goadIndex?.Conditional;

    /// <summary>CR 701.15 â€” goad this creature until the goader's next turn.
    /// A second goad from the same seat adds nothing and does not refresh it.</summary>
    internal bool Goad(Player goader, Permanent creature) =>
        Goad(goader, creature, DurationDef.UntilYourNextTurn);

    internal bool Goad(Player goader, Permanent creature, DurationDef duration, ICard? source = null,
        Player? namedPlayer = null, ResolutionContext? resolution = null, bool includeNoncreatureSource = false)
    {
        var seat = GoadSeatIndex(goader);
        if (seat < 0 || goader.HasLost || creature.Controller?.Game != this
            || !creature.IsPresentOnBattlefield
            || !(includeNoncreatureSource && ReferenceEquals(creature, source)) && !creature.IsEffectivelyCreature())
            return false;

        var bit = 1u << seat;
        var alreadyGoaded = (GoadersOf(creature) & bit) != 0;
        // CR 701.15d: another ordinary goad adds nothing. An explicit duration (CR 611.2b)
        // can keep the same designation after the ordinary one ends, without adding requirements.
        if (alreadyGoaded && duration is not DurationDef.Conditional) return false;

        var status = creature.LiveState;
        var tracked = TrackedObject.Of(creature)!;
        if (duration == DurationDef.UntilYourNextTurn)
        {
            status.OrdinaryGoaders |= bit;
            EnsureResolvedGoadSeat(seat).Ordinary[tracked.Ref] = tracked;
            return true;
        }
        if (duration is DurationDef.Conditional condition)
        {
            if ((status.LastingGoaders & bit) != 0 && !status.ConditionalGoads.Any(g => g.Seat == seat))
                return false; // This seat's existing designation already lasts indefinitely.
            if (status.ConditionalGoads.Any(g => g.Seat == seat
                && g.Duration.SameCondition(condition, source, namedPlayer))) return false;
            var binding = new BoundDuration(condition, source, creature, goader, namedPlayer);
            if (!binding.CanStart(Services.Effects, resolution)) return false;
            status.ConditionalGoads = status.ConditionalGoads.Add(new(seat, binding));
        }
        else if (duration != DurationDef.Indefinite)
            throw new ArgumentException("Unsupported resolved goad duration.", nameof(duration));

        status.LastingGoaders |= bit;
        (EnsureResolvedGoadSeat(seat).Lasting ??= []).Add(tracked.Ref);
        if (duration is DurationDef.Conditional) TrackConditionalGoad(tracked);
        return !alreadyGoaded;
    }

    internal static uint GoadersOf(Permanent creature) => creature.IsPresentOnBattlefield
        ? (creature.Controller?.Game?.StaticGoadersOf(creature) ?? 0) | ResolvedGoadersOf(creature)
        : 0;

    /// <summary>Whether this player goading the creature now would add nothing (CR 701.15d).</summary>
    internal bool IsGoadedBy(Player goader, Permanent creature) =>
        GoadSeatIndex(goader) is >= 0 and var seat && (GoadersOf(creature) & (1u << seat)) != 0;

    private Dictionary<uint, IReadOnlyList<Guid>>? _publicGoaders;
    private IReadOnlyList<Player>? _publicGoadOrder;

    // Public designation for snapshots (CR 701.15, 800.4m). Masks use stable
    // seats, so walk the run's order and keep seats that have since departed.
    // An immutable list is shared by all views and objects with the same mask.
    internal IReadOnlyList<Guid>? GoaderIdsInTurnOrder(Permanent creature)
    {
        var goaders = GoadersOf(creature);
        if (goaders == 0) return null;

        var seats = Services.Registries.Players.Players;
        var order = seats.Count > 0 ? seats : Players;
        var cache = _publicGoaders ??= [];
        if (!ReferenceEquals(_publicGoadOrder, order))
        {
            cache.Clear();
            _publicGoadOrder = order;
        }
        if (cache.TryGetValue(goaders, out var ids)) return ids;

        var ordered = new Guid[BitOperations.PopCount(goaders)];
        var next = 0;
        foreach (var player in order)
        {
            var seat = GoadSeatIndex(player);
            if (seat >= 0 && (goaders & (1u << seat)) != 0) ordered[next++] = player.Id;
        }
        ids = Array.AsReadOnly(ordered);
        cache.Add(goaders, ids);
        return ids;
    }

    // CR 508.1m, 701.15: refresh the static designations once, then read only the declared attackers' masks.
    internal bool HasGoadedAttacker(CombatState combat, IReadOnlyList<AttackerDeclaration>? declared)
    {
        if (Services.AttackRestrictions.RefreshRequirements is not null) RefreshStaticGoads();
        if (_goadIndex is null) return false;

        if (declared is not null)
        {
            for (var i = 0; i < declared.Count; i++)
                if (IsGoaded(declared[i].Attacker)) return true;
        }
        else
        {
            foreach (var attack in combat.DeclaredAttackerObjects())
                if (attack.Card is Permanent creature && IsGoaded(creature)) return true;
        }
        return false;

        bool IsGoaded(Permanent creature) => (ResolvedGoadersOf(creature) | CachedStaticGoaders(creature)) != 0;
    }

    private static uint ResolvedGoadersOf(Permanent creature) =>
        creature.ExistingPermanentState is { } status ? status.OrdinaryGoaders | status.LastingGoaders : 0;

    private Dictionary<Permanent, uint>? _staticGoadMasks;
    private uint _staticGoadSeats;
    private long _staticGoadGeneration = -1;

    internal void WatchStaticGoads() => Services.AttackRestrictions.RefreshRequirements = RefreshStaticGoads;

    private uint StaticGoadersOf(Permanent creature)
    {
        if (Services.AttackRestrictions.RefreshRequirements is null) return 0;
        RefreshStaticGoads();
        return CachedStaticGoaders(creature);
    }

    private uint CachedStaticGoaders(Permanent creature) => _staticGoadMasks?.GetValueOrDefault(creature) ?? 0;

    // CR 611.3a. Refresh from one board generation before reading the requirement
    // registry. The predicates themselves only read the resolved and cached masks.
    private void RefreshStaticGoads()
    {
        var effects = Services.Effects;
        if (_staticGoadGeneration == effects.Generation) return;
        _staticGoadGeneration = effects.Generation;
        _staticGoadMasks?.Clear();
        var previousSeats = _staticGoadSeats;
        _staticGoadSeats = 0;
        if (effects.StaticGoads is { Count: > 0 } sources)
        {
            effects.Observe(() =>
            {
                foreach (var source in sources) CollectStaticGoads(source);
                return true;
            });
        }
        else Services.AttackRestrictions.RefreshRequirements = null;

        var changedSeats = previousSeats ^ _staticGoadSeats;
        for (var i = 0; changedSeats != 0 && i < Players.Count; i++)
        {
            var bit = 1u << i;
            if ((changedSeats & bit) == 0) continue;
            changedSeats &= ~bit;
            if ((_staticGoadSeats & bit) != 0) EnsureGoadSeat(i);
            else DropEmptyGoadSeat(i, GoadSeats![i]!);
        }
    }

    private void CollectStaticGoads(DefinedStaticEffect source)
    {
        if (!Services.Effects.IsInForce(source) || source.Anchor.Controller is not { HasLost: false } controller) return;
        var index = GoadSeatIndex(controller);
        if (index < 0) return;
        var bit = 1u << index;
        switch (source.Def.Affects)
        {
            case SourceSelector:
                Add(source.Anchor);
                break;
            case AttachedToSelector:
                if (source.Anchor.AttachedTo is { } host) Add(host);
                break;
            case ZoneSelector:
                foreach (var player in Players)
                    foreach (var card in player.Zones.Battlefield.CardsView)
                        if (card is Permanent permanent) Add(permanent);
                break;
        }

        void Add(Permanent creature)
        {
            if (!creature.IsPresentOnBattlefield || !source.AppliesTo(creature) || !creature.IsEffectivelyCreature())
                return;
            (_staticGoadMasks ??= new(ReferenceEqualityComparer.Instance))[creature] = CachedStaticGoaders(creature) | bit;
            _staticGoadSeats |= bit;
        }
    }

    internal bool RemoveResolvedGoads(Permanent creature)
    {
        if (!creature.IsPresentOnBattlefield || creature.Controller?.Game != this || ResolvedGoadersOf(creature) == 0)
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
        var seats = (_goadIndex ??= new GoadIndex(Players.Count)).Seats;
        if (seats[index] is not { } seat)
        {
            var goader = Players[index];
            var bit = 1u << index;
            seat = new GoadSeat(
                new AttackRequirement((attacker, _) => IsGoaded(attacker)),
                new AttackRequirement((attacker, defender) => defender is Player player
                    && !ReferenceEquals(player, goader) && IsGoaded(attacker)));
            seats[index] = seat;
            // The game's own requirements, never the ability of a permanent that is being installed.
            using var none = Effects.StandingSource.Of(null);
            Services.AttackRestrictions.Register(seat.Attack);
            Services.AttackRestrictions.Register(seat.OtherPlayer);
            // #5824 — they read this game; a copy of it registers its own.
            Services.Wiring.Add(seat.Attack);
            Services.Wiring.Add(seat.OtherPlayer);

            bool IsGoaded(Permanent attacker) =>
                ((ResolvedGoadersOf(attacker) | CachedStaticGoaders(attacker)) & bit) != 0;
        }

        return seat;
    }

    private GoadSeat EnsureResolvedGoadSeat(int index)
    {
        var seat = EnsureGoadSeat(index);
        if (_goadIndex!.WatchesResolved) return seat;

        // Resolved goads index objects across moves and reversal. Static masks refresh from the board generation.
        _goadIndex.WatchesResolved = true;
        var bus = (EventBus)Services.EventBus;
        bus.SubscribeWiring<CardMovedEvent>(PruneSingleGoad);
        bus.SubscribeWiring<CardsMovedTogetherEvent>(PruneGoadBatch);
        Services.Zones.MoveTakenBack += RestoreGoadIndex;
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
            uint expired = 0;
            uint stillActive = 0;
            for (var i = status.ConditionalGoads.Length - 1; i >= 0; i--)
            {
                var (seat, duration) = status.ConditionalGoads[i];
                if (duration.Holds(Services.Effects))
                {
                    stillActive |= 1u << seat;
                    continue;
                }
                status.ConditionalGoads = status.ConditionalGoads.RemoveAt(i);
                expired |= 1u << seat;
            }
            expired &= ~stillActive;
            if (expired != 0) status.LastingGoaders &= ~expired;
            while (expired != 0)
            {
                var seat = BitOperations.TrailingZeroCount(expired);
                expired &= expired - 1;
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
        if (seat.Ordinary.Count != 0 || seat.Lasting is { Count: > 0 } || (_staticGoadSeats & (1u << index)) != 0)
            return;
        Services.AttackRestrictions.Unregister(seat.Attack);
        Services.AttackRestrictions.Unregister(seat.OtherPlayer);
        Services.Wiring.Remove(seat.Attack);
        Services.Wiring.Remove(seat.OtherPlayer);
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
        // CR 734.1 â€” the rollback restored the original object's mask, so the
        // index must again name that object.
        if (card is not Permanent { Zone: ZoneType.Battlefield } creature) return;
        if (ResolvedGoadersOf(creature) == 0) return;

        var status = creature.LiveState;
        var tracked = TrackedObject.Of(creature)!;
        for (var i = 0; i < Players.Count; i++)
        {
            var bit = 1u << i;
            if ((status.OrdinaryGoaders & bit) != 0) EnsureResolvedGoadSeat(i).Ordinary[tracked.Ref] = tracked;
            if ((status.LastingGoaders & bit) != 0) (EnsureResolvedGoadSeat(i).Lasting ??= []).Add(tracked.Ref);
        }
        if (!status.ConditionalGoads.IsEmpty) TrackConditionalGoad(tracked);
    }

    // CR 734.1 — keep duration checkpoints from observing a partially restored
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

    internal void RestoreGoadsFrom(Game source, ClonedGame state)
    {
        if (source.GoadSeats is not { } seats
            || !Array.Exists(seats, static seat => seat is { Ordinary.Count: > 0 } or { Lasting.Count: > 0 })) return;

        // CopyFor preserves the mask. Translate seat bits via the copy's player
        // map before rebuilding its index and predicates from that copied state.
        var newSeats = source.Players.Select(p =>
            state.PlayerMap.TryGetValue(p, out var player) ? GoadSeatIndex(player) : -1).ToArray();

        foreach (var card in state.CardMap.Values)
        {
            if (card is not Permanent { Zone: ZoneType.Battlefield } creature) continue;
            if (ResolvedGoadersOf(creature) == 0) continue;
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

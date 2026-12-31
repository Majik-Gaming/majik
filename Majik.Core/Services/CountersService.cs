using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Services;

/// <summary>
/// The counter funnel: every counter put on or removed from a permanent goes
/// through here (the raw <see cref="CounterCollection"/> mutators are banned
/// elsewhere). A placement is offered to the <see cref="ReplacementBus"/>, so
/// Hardened Scales and Doubling Season can rewrite the amount and Solemnity can
/// stop it (CR 614.1a, 614.17), then committed, then announced by a
/// <see cref="CounterAddedEvent"/> for "whenever one or more counters are put
/// on …" abilities (CR 122.6, 603.2).
///
/// CR 614 — replacement effects observe a single "would happen" event for the
/// entire placement, regardless of count; the announcement carries the amount
/// after them.
/// </summary>
public static class CountersService
{
    /// <summary>CR 122.1, 400.7. A resolving "on this permanent" instruction. The original
    /// binding supplies the source only when resolving an effect directly.</summary>
    internal static void AddToSource(ResolutionContext resolution, ICard binding,
        CounterType type, int amount = 1, ReplacementBus? replacements = null)
    {
        if (resolution.CurrentSource(binding) is { } self)
            Add(self, type, amount, replacements);
    }

    /// <summary>
    /// Place <paramref name="amount"/> counters of <paramref name="type"/> on
    /// <paramref name="target"/>. Returns the amount placed (which may differ
    /// after replacements); 0 when the placement was cancelled.
    /// <paramref name="byEffect"/> is <see cref="CounterAddIntent.ByEffect"/>:
    /// false for a cost or damage.
    /// <para><paramref name="putBy"/> is the player who puts the counters
    /// (CR 122.1; <see cref="CounterAddIntent.PutBy"/>), for "if you would put"
    /// and "if an opponent would put". Left out it is the controller of the
    /// spell or ability that is resolving, else the controller of the
    /// permanent: a cost it pays, a lore counter its controller adds as a
    /// turn-based action (CR 715.2b). The one that is neither passes it:
    /// infect and wither damage (CR 120.3d, 702.90c).</para>
    /// <para><paramref name="replacements"/> and <paramref name="eventBus"/>
    /// default to those of the game the permanent's controller is in, so a
    /// caller never has to hold them (#3979). Only with none at all (a bare
    /// unit test) is it a plain add.</para>
    /// </summary>
    public static int Add(
        Permanent target,
        CounterType type,
        int amount = 1,
        ReplacementBus? replacements = null,
        IEventBus? eventBus = null,
        bool byEffect = true,
        Player? putBy = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (amount <= 0) return 0;

        var player = target.Controller ?? target.Owner;
        putBy ??= PutBy(player, byEffect) ?? player;
        return Add(new CounterAddIntent(target, type, amount) { ByEffect = byEffect, PutBy = putBy }, replacements, eventBus);
    }

    internal static int Add(CounterAddIntent intent, ReplacementBus? replacements, IEventBus? eventBus = null)
    {
        var target = intent.Target;
        var player = target.Controller ?? target.Owner;
        eventBus ??= EventsFor(target);
        if (Prepare(intent, replacements ?? player?.Replacements) is not { } placement) return 0;

        var before = placement.Target.Counters.Count(placement.Type);
        Commit(placement);
        // One announcement per recipient, however many counters (CR 603.2c).
        AnnouncePlacement(placement, before, eventBus);
        return placement.Amount;
    }

    /// <summary>CR 614.1, 616.1. A resolving placement awaits a choice of replacement effects.</summary>
    internal static async ValueTask AddAsync(CounterAddIntent intent, ResolutionContext resolution)
    {
        if (await PrepareAsync(intent, resolution).ConfigureAwait(false) is not { } placement) return;
        var before = placement.Target.Counters.Count(placement.Type);
        Commit(placement);
        AnnouncePlacement(placement, before, EventsFor(placement.Target));
    }

    /// <summary>CR 101.4, 122.6. Commit placements with different players together after their replacements.</summary>
    internal static async ValueTask AddTogetherAsync(IReadOnlyList<CounterAddIntent> intents, ResolutionContext resolution)
    {
        if (intents.Count == 0) return;
        var placements = new List<(CounterAddIntent Intent, IEventBus? Events, int Before)>(intents.Count);
        var prepared = new List<(CounterAddIntent Intent, ObjectRef Reference)>(intents.Count);
        foreach (var intent in intents)
            if (await PrepareAsync(intent, resolution).ConfigureAwait(false) is { } placement)
                prepared.Add((placement, placement.Target.Ref));
        foreach (var (placement, subject) in prepared)
            if (placement.PutBy is not { HasLost: true } && TrackedObject.OnBattlefield(placement.Target, subject) is not null)
                placements.Add((placement, EventsFor(placement.Target), placement.Target.Counters.Count(placement.Type)));
        CommitTogether(placements.Select(p => (object)p.Intent.Target).ToArray(), placements);
    }

    private static async ValueTask<CounterAddIntent?> PrepareAsync(CounterAddIntent intent, ResolutionContext resolution)
    {
        var original = intent.Target.Ref;
        if (!intent.Target.IsPresentOnBattlefield || intent.Amount <= 0 || intent.PutBy is { HasLost: true }) return null;
        var bus = (intent.Target.Controller ?? intent.Target.Owner)?.Replacements;
        var result = bus is null ? intent : await bus.ApplyAsync(intent, resolution).ConfigureAwait(false);
        return result is { Amount: > 0, Target.IsPresentOnBattlefield: true }
            && TrackedObject.OnBattlefield(intent.Target, original) is not null
            && intent.PutBy is not { HasLost: true } ? result : null;
    }

    /// <summary>Put counters on the selected permanents together (CR 608.2c, 122.6). Replacements apply to each
    /// recipient's placement (CR 614.16) and see the position before any recipient is changed. The group is
    /// committed in one layer change, and only then is each recipient's placement announced, once.</summary>
    internal static long AddTogether(IReadOnlyList<object> group, CounterType type, int amount, Player putBy,
        bool countOnCreatures = false)
    {
        if (amount <= 0 || group.Count == 0) return 0;
        if (group.Count == 1)
        {
            if (group[0] is not Permanent target) return 0;
            if (!countOnCreatures) return Add(target, type, amount, putBy: putBy);
            var events = EventsFor(target);
            var intent = new CounterAddIntent(target, type, amount) { ByEffect = true, PutBy = putBy };
            if (Prepare(intent, (target.Controller ?? target.Owner)?.Replacements) is not { } placed) return 0;
            var applied = Count(placed);
            var before = placed.Target.Counters.Count(placed.Type);
            Commit(placed);
            AnnouncePlacement(placed, before, events);
            return applied;
        }

        var placements = new List<(CounterAddIntent Intent, IEventBus? Events, int Before)>(group.Count);
        long placedCount = 0;
        foreach (var affected in group)
        {
            if (affected is not Permanent target) continue;
            var intent = new CounterAddIntent(target, type, amount) { ByEffect = true, PutBy = putBy };
            if (Prepare(intent, (target.Controller ?? target.Owner)?.Replacements) is not { } placed) continue;
            placements.Add((placed, EventsFor(target), placed.Target.Counters.Count(placed.Type)));
            placedCount += Count(placed);
        }

        CommitTogether(group, placements);
        return placedCount;

        int Count(CounterAddIntent placed) => !countOnCreatures || placed.Type == type && placed.PutBy == putBy
            && placed.Target.IsPresentOnBattlefield && placed.Target.IsEffectivelyCreature() ? placed.Amount : 0;
    }

    /// <summary>CR 701.10e. Snapshot the amounts across the entire group before offering any placements.
    /// A replacement may change the amount put on, including cancelling it (CR 614.1, 616.1).</summary>
    internal static void DoubleTogether(IReadOnlyList<object> group, CounterType? kind, Player putBy, bool onlyCreatures)
    {
        List<CounterAddIntent>? additions = null;
        foreach (var affected in group)
        {
            if (affected is not Permanent { IsPresentOnBattlefield: true } target
                || onlyCreatures && !target.IsEffectivelyCreature()) continue;

            if (kind is { } counter)
            {
                var count = target.Counters.Count(counter);
                if (count > 0)
                    (additions ??= []).Add(new(target, counter, count) { PutBy = putBy, ByEffect = true });
            }
            else if (target.Counters.HasAny)
            {
                foreach (var (type, amount) in target.Counters.All)
                    if (amount > 0)
                        (additions ??= []).Add(new(target, type, amount) { PutBy = putBy, ByEffect = true });
            }
        }

        if (additions is null) return;
        if (additions is [var single])
        {
            Add(single, null);
            return;
        }

        var placements = new List<(CounterAddIntent Intent, IEventBus? Events, int Before)>(additions.Count);
        foreach (var addition in additions)
        {
            var target = addition.Target;
            if (Prepare(addition, (target.Controller ?? target.Owner)?.Replacements) is { } placed)
                placements.Add((placed, EventsFor(placed.Target), placed.Target.Counters.Count(placed.Type)));
        }

        CommitTogether(group, placements);
    }

    private static void CommitTogether(IReadOnlyList<object> group,
        List<(CounterAddIntent Intent, IEventBus? Events, int Before)> placements)
    {
        using (Affecting.ChangeTogether(group))
            foreach (var (intent, _, _) in placements)
                Commit(intent);

        foreach (var (intent, events, before) in placements)
            AnnouncePlacement(intent, before, events);
    }

    private static CounterAddIntent? Prepare(CounterAddIntent intent, ReplacementBus? replacements)
    {
        // CR 702.26b. Nothing affects a phased-out permanent, whoever still holds it.
        if (intent.Target.IsPhasedOut) return null;
        var placement = replacements is null ? intent : replacements.Apply(intent);
        return placement is { Amount: > 0 } ? placement : null;
    }

    private static void Commit(CounterAddIntent intent) => intent.Target.Counters.Add(intent.Type, intent.Amount);

    // Counters seeded outside the battlefield are not placements on a permanent (CR 122.6).
    private static IEventBus? EventsFor(Permanent target)
    {
        if (!target.IsPresentOnBattlefield) return null;
        var player = target.Controller ?? target.Owner;
        return player?.Game?.Services.EventBus ?? player?.AttachedEventBus;
    }

    private static void AnnouncePlacement(CounterAddIntent placement, int before, IEventBus? events) =>
        events?.Publish(new CounterAddedEvent(placement.Target, placement.Type, placement.Amount, before));

    /// <summary>CR 122.1 — who puts counters now: the controller of the spell or
    /// ability resolving in the game of <paramref name="seat"/>, else null.</summary>
    internal static Player? PutBy(Player? seat, bool byEffect = true) =>
        byEffect ? seat?.Game?.Services.Stack.CurrentlyResolving?.Controller : null;

    /// <summary>
    /// Remove up to <paramref name="amount"/> counters of
    /// <paramref name="type"/> from <paramref name="target"/> (CR 122.1).
    /// Returns how many were removed.
    /// </summary>
    public static int Remove(Permanent target, CounterType type, int amount = 1)
    {
        ArgumentNullException.ThrowIfNull(target);
        var removed = Math.Min(Math.Max(amount, 0), target.Counters.Count(type));
        if (removed <= 0) return 0;
        target.Counters.Remove(type, removed);
        Announce(target, type, removed);
        return removed;
    }

    // CR 704.5q, 704.8. The departed object's counters belong to the look-back state.
    // The event records the debits against its old ref without editing the old or new object.
    internal static void CancelOpposed(Permanent target, ObjectRef original, bool survives, int plus, int minus,
        IEventBus? bus, List<Action> notify)
    {
        var amount = Math.Min(plus, minus);
        if (survives)
        {
            target.Counters.CancelOpposed(amount);
            if (target.Counters.OnMutated is { } observer) notify.Add(observer);
        }
        var seat = target.Controller ?? target.Owner;
        bus ??= seat?.Game?.Services.EventBus ?? seat?.AttachedEventBus;
        if (bus is not { } events) return;
        notify.Add(() =>
        {
            events.Publish(new CountersRemovedEvent(target, CounterType.PlusOnePlusOne, amount, plus - amount) { Object = original });
            events.Publish(new CountersRemovedEvent(target, CounterType.MinusOneMinusOne, amount, minus - amount) { Object = original });
        });
    }

    // CR 603.2c — one event per removal, however many counters.
    private static void Announce(Permanent target, CounterType type, int removed)
    {
        if (!target.IsPresentOnBattlefield) return;
        var player = target.Controller ?? target.Owner;
        (player?.Game?.Services.EventBus ?? player?.AttachedEventBus)
            ?.Publish(new CountersRemovedEvent(target, type, removed, target.Counters.Count(type)));
    }

    /// <summary>Remove every counter of <paramref name="type"/> from
    /// <paramref name="target"/>. Returns how many there were.</summary>
    public static int RemoveAll(Permanent target, CounterType type)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Remove(target, type, target.Counters.Count(type));
    }

    /// <summary>Remove every counter of every kind from
    /// <paramref name="target"/> ("remove all counters"). Returns how many
    /// there were.</summary>
    public static int RemoveAll(Permanent target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var kinds = target.Counters.All.Where(c => c.Value > 0).ToList();
        var removed = target.Counters.Clear();
        foreach (var (kind, count) in kinds) Announce(target, kind, count);
        return removed;
    }

    /// <summary>Counters on a suspended card (CR 702.62a). A card in exile is
    /// not a permanent, so no counter replacement and no "counters are put on a
    /// permanent" ability covers them.</summary>
    internal static void AddToExiledCard(CounterCollection counters, CounterType type, int amount) =>
        counters.Add(type, amount);

    /// <summary>The removal counterpart of <see cref="AddToExiledCard"/>.</summary>
    internal static void RemoveFromExiledCard(CounterCollection counters, CounterType type, int amount) =>
        counters.Remove(type, amount);

    /// <summary>
    /// False while something says counters of this kind can't be put on
    /// <paramref name="target"/> (Solemnity, Suncleanser): a cost that puts one
    /// there can't be paid. A replacement that only lowers the number (Vizier
    /// of Remedies) leaves the cost payable.
    /// </summary>
    public static bool CanPut(Permanent target, CounterType type, ReplacementBus? replacements = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        return CanPut(new CounterAddIntent(target, type, 1) { ByEffect = false }, replacements);
    }

    // Costs and optional effects check the actual placement, including who puts the counters (CR 118.3, 118.12).
    internal static bool CanPut(CounterAddIntent intent, ReplacementBus? replacements = null)
    {
        replacements ??= (intent.Target.Controller ?? intent.Target.Owner)?.Replacements;
        return replacements?.Prohibits(intent) != true;
    }
}

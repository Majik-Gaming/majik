using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Effects;

/// <summary>
/// CR 502.3 / CR 614.6 — the per-game registry of what keeps permanents from
/// untapping in an untap step. Sibling of
/// <see cref="Majik.Core.Rules.CastingRestrictions"/>; same source-token
/// shape so multiple sources stack without trampling.
///
/// <para>
/// <b>"… next untap step"</b> (CR 611.2b) is an entry of its own, ended by the
/// untap step itself right after its untap (<see cref="UntapStepHappened"/>),
/// never by an event. Three shapes: <see cref="SkipItsControllersNextUntapStep"/>
/// follows the permanent, so after a change of control it holds in the new
/// controller's next untap step (the Frost Breath ruling);
/// <see cref="SkipNextUntapStepOf(Permanent, Player)"/> names one player's next
/// untap step. Both are for one object (CR 400.7).
/// <see cref="SkipNextUntapStepOf(Player, CardType[])"/> names no object: it
/// changes the rules, so it covers whatever that player controls of those types
/// at that step (CR 611.2c).
/// </para>
///
/// The other predicate flavours are:
/// <list type="bullet">
///   <item><b>Permanent skip</b> — a resolved restriction on one object.
///         Static abilities use <see cref="RuleEffects.StaticDoesNotUntap"/>.</item>
///   <item><b>Subtype skip</b> — "permanents with the given subtype don't
///         untap during their controllers' untap steps". Symmetric: the
///         predicate fires against any permanent with the subtype regardless
///         of who controls it or whose untap step is current.</item>
///   <item><b>Untap count cap</b> — "players can't untap more than N
///         &lt;filter&gt; during their untap steps" (Static Orb / Winter
///         Orb / Smoke). Enforced per-player by
///         <see cref="ApplyCountCaps(IReadOnlyList{Permanent}, Player)"/>:
///         out of the candidate permanents that match the cap's filter,
///         only the first <c>N</c> are allowed to untap; the rest are
///         tap-locked. Caps stack — when multiple caps apply, the result
///         is the intersection (a permanent is untap-locked if ANY cap
///         excludes it). Each cap carries an <c>IsActive</c> gate so
///         "as long as Static Orb is untapped" conditional caps re-check
///         their source's tap state at consultation time without needing
///         a tap-event surface.</item>
/// </list>
///
/// <see cref="Majik.Core.Game.TurnDriver"/>'s <c>UntapStep</c> consults
/// <see cref="ShouldSkipUntap(Permanent, Player)"/> before untapping each
/// permanent — true => skip — and then asks
/// <see cref="ApplyCountCaps(IReadOnlyList{Permanent}, Player)"/> to thin
/// the remaining candidate list by cap. Sources register on enter-the-
/// battlefield and remove on leave-the-battlefield via lifecycle binders
/// such as <see cref="UntapCountCapStaticEffect"/>.
///
/// <para>
/// Like its sibling <see cref="Majik.Core.Rules.CastingRestrictions"/>, the
/// backing state is <b>not</b> a single process-global static. It lives in an
/// <see cref="AmbientRegistryStore{TStore}"/> scoped per-game via
/// <see cref="Majik.Core.Game.Game.EnterScope"/> (installed at game start),
/// so concurrent matches see independent untap-skip state and a finished
/// match's entries are reclaimed with its game. Outside any game scope
/// (direct-construction unit tests) the static API resolves a process-wide
/// fallback store, so the existing call sites keep working unchanged.
/// </para>
///
/// Tests that mutate the registry should call <see cref="Clear"/> in a
/// fixture/dispose path to avoid leakage across cases.
/// </summary>
public static class UntapStepRestrictions
{
    /// <summary>
    /// Per-game store: the three untap-skip rails plus the lock that guards
    /// them. One instance is minted per game scope (and one process-wide
    /// fallback backs direct-construction call sites).
    /// </summary>
    public sealed class Store
    {
        // Per-permanent skip: while at least one entry targets a permanent, it
        // does not untap. Entries keyed by source token so multiple effects can
        // stack without trampling each other.
        internal readonly List<(object Token, Permanent Target, Permanent? Source)> PermanentSkips = new();
        // "Doesn't untap during … next untap step", in the order made.
        internal readonly List<NextUntapSkip> NextUntapSkips = new();
        // The number the next entry gets.
        internal long NextUntapSeq;
        // Subtype skip: while at least one entry targets a subtype, every
        // permanent with that subtype is skipped regardless of controller. The
        // token guarantees per-source removability.
        internal readonly List<(object Token, CardSubtype Subtype, Permanent? Source)> SubtypeSkips = new();
        // Count caps: while at least one cap is registered, the untap step's
        // candidate list (after ShouldSkipUntap thinning) is filtered through
        // ApplyCountCaps so any cap's filter selects at most MaxCount survivors.
        // Each cap has an IsActive gate so "as long as <source> is untapped"
        // riders re-check at consultation time without a tap-event surface.
        internal readonly List<UntapCountCap> CountCaps = new();
        // Extra-untap: while at least one entry targets a permanent, that
        // permanent ALSO untaps during each OTHER player's untap step (the
        // inverse of a skip — Endbringer's "Untap this creature during each
        // other player's untap step", CR 502.1 + the printed static).
        // Keyed by source token for per-source removability.
        internal readonly List<(object Token, Permanent Target, Permanent? Source)> ExtraUntaps = new();
        // CR 500.9, 614.10a: whole steps, distinct from effects on what untaps.
        internal Dictionary<Guid, (int Skips, int Extras)>? ScheduledSteps;
        // CR 702.26n: their turns have been passed since the last actual untap step.
        internal HashSet<Guid>? DepartedReturnSeats;
        internal readonly object Gate = new();

        /// <summary>#5824 — a copy of the game untaps as the game does (CR 502.3).</summary>
        internal void CarryInto(Store copy, SimRebinder rebinder)
        {
            lock (Gate)
            {
                Permanent? Of(Permanent? source) => (Permanent?)rebinder.Rebind(source);
                foreach (var (token, target, source) in PermanentSkips) copy.PermanentSkips.Add((rebinder.Bound(token), rebinder.Bound(target), Of(source)));
                foreach (var skip in NextUntapSkips)
                    copy.NextUntapSkips.Add(skip with
                    {
                        Target = skip.Target is null ? null : rebinder.Bound(skip.Target),
                        Of = skip.Of is null ? null : rebinder.Bound(skip.Of),
                    });
                copy.NextUntapSeq = NextUntapSeq;
                foreach (var (token, subtype, source) in SubtypeSkips) copy.SubtypeSkips.Add((rebinder.Bound(token), subtype, Of(source)));
                foreach (var cap in CountCaps) copy.CountCaps.Add(rebinder.Bound(cap));
                foreach (var (token, target, source) in ExtraUntaps) copy.ExtraUntaps.Add((rebinder.Bound(token), rebinder.Bound(target), Of(source)));
                if (ScheduledSteps is not null) copy.ScheduledSteps = new(ScheduledSteps);
                if (DepartedReturnSeats is not null) copy.DepartedReturnSeats = new(DepartedReturnSeats);
            }
        }
    }

    /// <summary>
    /// One "doesn't untap during … next untap step". With a
    /// <paramref name="Target"/>: <paramref name="Of"/> null is "its
    /// controller's", which holds in the untap step of whoever controls the
    /// target then and ends with that step; otherwise it holds in
    /// <paramref name="Of"/>'s untap step only and ends with it.
    /// <paramref name="Object"/> is the object it was made for (CR 400.7: not
    /// the card's next one). Without a target it holds, in <paramref name="Of"/>'s
    /// untap step, for every permanent <paramref name="Of"/> controls then with
    /// one of <paramref name="Types"/> (CR 611.2c). <paramref name="Seq"/> orders
    /// the entries, so a step ends only what was made before it began.
    /// </summary>
    internal readonly record struct NextUntapSkip(
        long Seq, Permanent? Target, ObjectRef Object, Player? Of, ImmutableArray<CardType> Types)
    {
        internal bool Names(Player active) => ReferenceEquals(Of ?? Target!.Controller, active);

        internal bool Covers(Permanent permanent, Player untappingPlayer)
        {
            if (Target is not null) return ReferenceEquals(Target, permanent) && Object == permanent.Ref;
            if (!ReferenceEquals(permanent.Controller, untappingPlayer)) return false;
            // The types it has now, in this step (CR 613.1d).
            foreach (var type in Types)
            {
                if (CurrentCharacteristics.HasType(permanent, type)) return true;
            }
            return false;
        }

        internal bool Gone => Target is not null && Object != Target.Ref;
    }

    private static readonly AmbientRegistryStore<Store> _ambient = new();

    private static Store Current => _ambient.Current;

    internal static void SkipNextStep(Player player) => ScheduleStep(player, skips: 1, extras: 0);

    internal static void AddStepAfterNextUntap(Player player) => ScheduleStep(player, skips: 0, extras: 1);

    private static void ScheduleStep(Player player, int skips, int extras)
    {
        var store = Current;
        lock (store.Gate)
        {
            var schedule = store.ScheduledSteps ??= [];
            var pending = schedule.GetValueOrDefault(player.Id);
            schedule[player.Id] = (pending.Skips + skips, pending.Extras + extras);
        }
    }

    internal static int TakeAdditionalSteps(Player player)
    {
        var store = Current;
        if (store.ScheduledSteps is not { } schedule) return 0;
        lock (store.Gate)
        {
            if (!schedule.TryGetValue(player.Id, out var pending)) return 0;
            SaveSchedule(schedule, player.Id, pending.Skips, 0);
            return pending.Extras;
        }
    }

    internal static bool SkipStep(Player player)
    {
        var store = Current;
        if (store.ScheduledSteps is not { } schedule) return false;
        lock (store.Gate)
        {
            if (!schedule.TryGetValue(player.Id, out var pending) || pending.Skips == 0) return false;
            SaveSchedule(schedule, player.Id, pending.Skips - 1, pending.Extras);
            return true;
        }
    }

    private static void SaveSchedule(Dictionary<Guid, (int Skips, int Extras)> schedule, Guid seat, int skips, int extras)
    {
        if (skips == 0 && extras == 0) schedule.Remove(seat);
        else schedule[seat] = (skips, extras);
    }

    internal static void DepartedTurnPassed(Player player)
    {
        var store = Current;
        lock (store.Gate) (store.DepartedReturnSeats ??= []).Add(player.Id);
    }

    internal static IReadOnlySet<Guid>? TakeDepartedReturnSeats()
    {
        var store = Current;
        if (store.DepartedReturnSeats is null) return null;
        lock (store.Gate)
        {
            var seats = store.DepartedReturnSeats;
            store.DepartedReturnSeats = null;
            return seats;
        }
    }

    /// <summary>
    /// Install a fresh per-game store as the ambient store for the current
    /// async flow until the returned scope is disposed. Used at game start so
    /// concurrent matches are isolated. See <see cref="Majik.Core.Game.GameRegistries"/>.
    /// </summary>
    public static IDisposable PushScope() => _ambient.Push(new Store());

    /// <summary>Install a game's own store (<see cref="Majik.Core.Game.GameRegistries"/>).</summary>
    internal static IDisposable PushScope(Store store) => _ambient.Push(store);

    /// <summary>
    /// Internal record for a count cap. <see cref="IsActive"/> is consulted
    /// at <see cref="ApplyCountCaps"/> time so the cap can gate on the
    /// source's live tap state (Static Orb / Winter Orb "as long as it is
    /// untapped" wording) without needing a TapEvent surface.
    /// </summary>
    public sealed class UntapCountCap
    {
        public object Token { get; }
        public int MaxCount { get; }
        public Func<Permanent, bool> Filter { get; }
        public Func<bool> IsActive { get; }
        /// <summary>CR 604.1 — whose static ability the cap is, if a permanent's.</summary>
        internal Permanent? Source { get; } = StandingSource.Current;

        public UntapCountCap(object token, int maxCount, Func<Permanent, bool> filter, Func<bool> isActive)
        {
            Token = token ?? throw new ArgumentNullException(nameof(token));
            if (maxCount < 0) throw new ArgumentOutOfRangeException(nameof(maxCount));
            MaxCount = maxCount;
            Filter = filter ?? throw new ArgumentNullException(nameof(filter));
            IsActive = isActive ?? throw new ArgumentNullException(nameof(isActive));
        }
    }

    /// <summary>
    /// Register a "<paramref name="permanent"/> doesn't untap during its
    /// controller's untap step" rider, keyed by <paramref name="token"/>.
    /// Idempotent for the same (token, permanent) pair.
    /// </summary>
    public static void MarkPermanentDoesNotUntap(object token, Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(permanent);
        var store = Current;
        lock (store.Gate)
        {
            foreach (var entry in store.PermanentSkips)
            {
                if (ReferenceEquals(entry.Token, token)
                    && ReferenceEquals(entry.Target, permanent))
                {
                    return;
                }
            }
            store.PermanentSkips.Add((token, permanent, StandingSource.Current));
        }
    }

    /// <summary>
    /// Register a "permanents with <paramref name="subtype"/> don't untap
    /// during their controllers' untap steps" rider, keyed by
    /// <paramref name="token"/>. Idempotent for the same (token, subtype)
    /// pair.
    /// </summary>
    public static void MarkSubtypeDoesNotUntap(object token, CardSubtype subtype)
    {
        ArgumentNullException.ThrowIfNull(token);
        var store = Current;
        lock (store.Gate)
        {
            foreach (var entry in store.SubtypeSkips)
            {
                if (ReferenceEquals(entry.Token, token) && entry.Subtype == subtype)
                {
                    return;
                }
            }
            store.SubtypeSkips.Add((token, subtype, StandingSource.Current));
        }
    }

    /// <summary>
    /// Register an "untap at most <paramref name="maxCount"/> permanents
    /// matching <paramref name="filter"/> per untap step" cap (Static Orb,
    /// Winter Orb, Smoke). The <paramref name="isActive"/> gate is consulted
    /// at <see cref="ApplyCountCaps"/> time so conditional caps ("as long
    /// as it is untapped") re-check the source's live tap state without
    /// a TapEvent surface. Idempotent for the same <paramref name="token"/>
    /// — the existing registration is replaced.
    /// </summary>
    public static void MarkUntapCountCap(
        object token,
        int maxCount,
        Func<Permanent, bool> filter,
        Func<bool> isActive)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(isActive);
        var store = Current;
        lock (store.Gate)
        {
            store.CountCaps.RemoveAll(e => ReferenceEquals(e.Token, token));
            store.CountCaps.Add(new UntapCountCap(token, maxCount, filter, isActive));
        }
    }

    /// <summary>
    /// Register a "<paramref name="permanent"/> untaps during each OTHER
    /// player's untap step too" rider (CR 502.1 + the printed static —
    /// Endbringer), keyed by <paramref name="token"/>. Idempotent for the
    /// same (token, permanent) pair. The normal "controller's own untap
    /// step" untap is unaffected; this only adds the extra untap during a
    /// non-controller's untap step.
    /// </summary>
    public static void MarkUntapsDuringOtherUntapSteps(object token, Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(permanent);
        var store = Current;
        lock (store.Gate)
        {
            foreach (var entry in store.ExtraUntaps)
            {
                if (ReferenceEquals(entry.Token, token)
                    && ReferenceEquals(entry.Target, permanent))
                {
                    return;
                }
            }
            store.ExtraUntaps.Add((token, permanent, StandingSource.Current));
        }
    }

    /// <summary>
    /// The permanents that should ALSO untap during
    /// <paramref name="untappingPlayer"/>'s untap step despite being
    /// controlled by another player (Endbringer's "untap this creature
    /// during each other player's untap step"). A permanent qualifies only
    /// when it is on the battlefield, currently tapped, and NOT controlled
    /// by <paramref name="untappingPlayer"/> (its controller's own untap
    /// step is handled by the normal pass). Filtering by current tap state
    /// at call time keeps the extra pass idempotent.
    /// </summary>
    public static IReadOnlyList<Permanent> ExtraUntapsDuring(Player untappingPlayer) =>
        ExtraUntapsDuring(untappingPlayer, null);

    private static IReadOnlyList<Permanent> ExtraUntapsDuring(Player untappingPlayer, UntapStep? step)
    {
        ArgumentNullException.ThrowIfNull(untappingPlayer);
        var store = Current;
        lock (store.Gate)
        {
            if (store.ExtraUntaps.Count == 0) return Array.Empty<Permanent>();
            var result = new List<Permanent>();
            foreach (var entry in store.ExtraUntaps)
            {
                // CR 613.1f — a source that lost the ability adds no untap.
                if (StandingSource.IsLost(entry.Source)) continue;
                var p = entry.Target;
                if (!p.IsPresentOnBattlefield) continue;
                if (!p.IsTapped) continue;
                // The permanent's OWN controller untap is the normal pass —
                // only the "each OTHER player" steps add the extra untap.
                if (ReferenceEquals(p.Controller, untappingPlayer)) continue;
                // It does not untap in a step it was kept from by name.
                if (HeldByNextUntap(store, p, untappingPlayer, step)) continue;
                if (!result.Contains(p)) result.Add(p);
            }
            return result;
        }
    }

    /// <summary>
    /// Remove every untap-skip entry (permanent, subtype, count cap, or
    /// extra-untap) registered under <paramref name="token"/>. Used when the
    /// source permanent leaves the battlefield.
    /// </summary>
    public static void RemoveAll(object token)
    {
        ArgumentNullException.ThrowIfNull(token);
        var store = Current;
        lock (store.Gate)
        {
            store.PermanentSkips.RemoveAll(e => ReferenceEquals(e.Token, token));
            store.SubtypeSkips.RemoveAll(e => ReferenceEquals(e.Token, token));
            store.CountCaps.RemoveAll(e => ReferenceEquals(e.Token, token));
            store.ExtraUntaps.RemoveAll(e => ReferenceEquals(e.Token, token));
        }
    }

    /// <summary>
    /// True if at least one registered restriction currently prevents
    /// <paramref name="permanent"/> from untapping during
    /// <paramref name="untappingPlayer"/>'s untap step. A "next untap step"
    /// restriction holds only in the step it names; the others hold in every
    /// player's.
    /// </summary>
    public static bool ShouldSkipUntap(Permanent permanent, Player untappingPlayer) =>
        ShouldSkipUntap(permanent, untappingPlayer, null);

    private static bool ShouldSkipUntap(Permanent permanent, Player untappingPlayer, UntapStep? step)
    {
        if (permanent == null) return false;
        var store = Current;
        lock (store.Gate)
        {
            foreach (var entry in store.PermanentSkips)
            {
                if (ReferenceEquals(entry.Target, permanent) && !StandingSource.IsLost(entry.Source)) return true;
            }
            if (HeldByNextUntap(store, permanent, untappingPlayer, step)) return true;
            foreach (var entry in store.SubtypeSkips)
            {
                if (!StandingSource.IsLost(entry.Source) && CurrentCharacteristics.HasSubtype(permanent, entry.Subtype)) return true;
            }
            return false;
        }
    }

    private static bool HeldByNextUntap(Store store, Permanent permanent, Player untappingPlayer, UntapStep? step)
    {
        if (step is { HasEndings: false }) return false;
        foreach (var skip in store.NextUntapSkips)
        {
            if (skip.Covers(permanent, untappingPlayer) && (step?.Ends(skip) ?? skip.Names(untappingPlayer)))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Apply registered count caps to <paramref name="candidates"/> (the
    /// list of permanents <paramref name="untappingPlayer"/> would untap
    /// this step). For each active cap (its <c>IsActive</c> gate returns
    /// true), at most <c>MaxCount</c> candidates matching the cap's filter
    /// survive — the rest are returned in the "blocked" set. When multiple
    /// caps overlap the result is the intersection (a permanent is blocked
    /// if ANY active cap excludes it).
    ///
    /// v1 selection order: printed iteration order over <paramref name="candidates"/>.
    /// Future hook for an "untap step bot heuristic" can re-order the
    /// candidates before this call (e.g. prefer artifact-mana-source land
    /// over a basic when Winter Orb caps to 1). The cap algorithm itself
    /// is greedy first-fit and order-sensitive.
    /// </summary>
    /// <returns>
    /// Set of permanents that are blocked from untapping by at least one
    /// active count cap. Caller should skip <see cref="Permanent.Untap"/>
    /// for these.
    /// </returns>
    public static HashSet<Permanent> ApplyCountCaps(
        IReadOnlyList<Permanent> candidates,
        Player untappingPlayer)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        _ = untappingPlayer; // v1 caps are symmetric — printed wording is "players"
        var blocked = new HashSet<Permanent>();
        if (candidates.Count == 0) return blocked;

        // Snapshot active caps under lock; evaluate IsActive outside lock
        // so caller-supplied gate predicates can touch any state without
        // re-entering the registry's monitor.
        List<UntapCountCap> snapshot;
        var store = Current;
        lock (store.Gate)
        {
            if (store.CountCaps.Count == 0) return blocked;
            snapshot = new List<UntapCountCap>(store.CountCaps);
        }

        foreach (var cap in snapshot)
        {
            if (StandingSource.IsLost(cap.Source) || !cap.IsActive()) continue;
            var remaining = cap.MaxCount;
            foreach (var perm in candidates)
            {
                if (!cap.Filter(perm)) continue;
                if (remaining > 0)
                {
                    remaining--;
                }
                else
                {
                    // Cap quota exhausted — this permanent is blocked by
                    // THIS cap. (Other caps may have already allowed it,
                    // but caps stack as intersections.)
                    blocked.Add(perm);
                }
            }
        }

        return blocked;
    }

    /// <summary>True if any count cap is currently registered (regardless
    /// of <c>IsActive</c> state). Used by callers that want to short-circuit
    /// the cap-thinning pass when no caps exist.</summary>
    public static bool HasCountCaps
    {
        get
        {
            var store = Current;
            lock (store.Gate) return store.CountCaps.Count > 0;
        }
    }

    /// <summary>Reset the active store. Test-only.</summary>
    public static void Clear()
    {
        var store = Current;
        lock (store.Gate)
        {
            store.PermanentSkips.Clear();
            store.NextUntapSkips.Clear();
            store.SubtypeSkips.Clear();
            store.CountCaps.Clear();
            store.ExtraUntaps.Clear();
            store.ScheduledSteps?.Clear();
            store.DepartedReturnSeats = null;
        }
    }

    /// <summary>
    /// "Tap that creature. It doesn't untap during its controller's next untap
    /// step." Taps <paramref name="victim"/> (CR 701.21a; nothing happens to one
    /// already tapped), then
    /// <see cref="SkipItsControllersNextUntapStep"/>. Nothing happens to a
    /// creature that has left the battlefield.
    /// </summary>
    public static void TapAndSkipNextUntapStep(Permanent victim, Player? causedBy = null)
    {
        ArgumentNullException.ThrowIfNull(victim);
        if (!victim.IsPresentOnBattlefield) return;

        Majik.Core.Primitives.Fx.Tap(victim, causedBy);
        SkipItsControllersNextUntapStep(victim);
    }

    /// <summary>
    /// "<paramref name="permanent"/> doesn't untap during its controller's next
    /// untap step" (CR 502.3, 611.2b). It follows the permanent: it holds in the
    /// untap step of the player who controls it then, and in no other player's.
    /// Made during that player's turn after their untap step, it waits for the
    /// next one.
    /// </summary>
    public static void SkipItsControllersNextUntapStep(Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        Add(permanent, of: null);
    }

    /// <summary>
    /// "<paramref name="permanent"/> doesn't untap during
    /// <paramref name="player"/>'s next untap step" (CR 502.3): exert's "your
    /// next untap step" (CR 701.43a) and "that player's next untap step". It
    /// holds in that player's untap step only, whoever controls the permanent
    /// then. Each call is its own restriction; two for the same step end
    /// together (CR 701.43b).
    /// </summary>
    public static void SkipNextUntapStepOf(Permanent permanent, Player player)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        ArgumentNullException.ThrowIfNull(player);
        Add(permanent, player);
    }

    /// <summary>
    /// "[Types] <paramref name="player"/> controls don't untap during their next
    /// untap step" ("lands you control … your next untap step", "creatures
    /// target player controls … that player's next untap step"; CR 502.3). It
    /// modifies the rules rather than any object, so the permanents it covers are
    /// the ones <paramref name="player"/> controls with one of
    /// <paramref name="types"/> in that step, including ones that arrive or gain
    /// the type after it began (CR 611.2c).
    /// </summary>
    public static void SkipNextUntapStepOf(Player player, params CardType[] types)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(types);
        if (types.Length == 0) throw new ArgumentException("Name the types it covers.", nameof(types));
        var store = Current;
        lock (store.Gate)
            store.NextUntapSkips.Add(new NextUntapSkip(store.NextUntapSeq++, null, default, player, [.. types]));
    }

    private static void Add(Permanent permanent, Player? of)
    {
        var store = Current;
        lock (store.Gate)
            store.NextUntapSkips.Add(new NextUntapSkip(store.NextUntapSeq++, permanent, permanent.Ref, of, []));
    }

    /// <summary>What <see cref="UntapStepHappened"/> may end: taken as the
    /// untap step begins, so one made during the step waits for the next
    /// (no player gets priority in it, CR 502.4).</summary>
    internal static long NextUntapMark
    {
        get
        {
            var store = Current;
            lock (store.Gate) return store.NextUntapSeq;
        }
    }

    // CR 502.3, 611.2a-b. Use the same selection to forbid the untap and to
    // end its restriction. Untapping other permanents can change controllers.
    // An entry names a step even when its target is already untapped.
    internal readonly struct UntapStep(Player active, HashSet<long>? ending)
    {
        internal bool ShouldSkipUntap(Permanent permanent) =>
            UntapStepRestrictions.ShouldSkipUntap(permanent, active, this);

        internal IReadOnlyList<Permanent> ExtraUntaps() => ExtraUntapsDuring(active, this);

        internal bool HasEndings => ending is not null;
        internal bool Ends(NextUntapSkip skip) => ending?.Contains(skip.Seq) == true;
    }

    internal static UntapStep DetermineUntapStep(Player active, long mark)
    {
        var store = Current;
        lock (store.Gate)
        {
            HashSet<long>? ending = null;
            foreach (var skip in store.NextUntapSkips)
            {
                if (skip.Seq >= mark) break;
                if (skip.Gone || skip.Names(active)) (ending ??= []).Add(skip.Seq);
            }
            return new(active, ending);
        }
    }

    internal static void UntapStepHappened(UntapStep step)
    {
        if (!step.HasEndings) return;
        var store = Current;
        lock (store.Gate)
        {
            for (var i = store.NextUntapSkips.Count - 1; i >= 0; i--)
                if (step.Ends(store.NextUntapSkips[i])) store.NextUntapSkips.RemoveAt(i);
        }
    }

    /// <summary>CR 800.4a — a player who left has no next untap step: what
    /// names it is dropped.</summary>
    internal static void PlayerLeft(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var store = Current;
        lock (store.Gate)
        {
            store.ScheduledSteps?.Remove(player.Id);
            for (var i = store.NextUntapSkips.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(store.NextUntapSkips[i].Of, player)) store.NextUntapSkips.RemoveAt(i);
            }
        }
    }
}

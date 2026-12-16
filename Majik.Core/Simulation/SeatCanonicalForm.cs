using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.Simulation;

/// <summary>
/// CR 400.2, 400.7, 613.7, 708.5 — the last step of a seat's copy: every identity and every moment it took from
/// the game it was made of is replaced by one that follows from the copy itself. An id the game gave sums up
/// everything built before it, a move count sums up where a card has been and a timestamp sums up both, so
/// each would tell the seat something of the cards it cannot see.
///
/// <para>The copy is walked once, from its zones in seat order and then from the game, through every field of
/// every object. An id gets a new one from the copy's own source as it is first met; an object
/// (<see cref="ObjectRef"/>) gets the name of its thread and its place in it (<see cref="SeatLives"/>); a
/// timestamp becomes its place among those the copy holds. The walk meets the same things in the same order in
/// any two copies that differ in nothing else, so what it hands out is the same. No type or field is named
/// here: one added later is renamed with the rest, or the readout guard finds its raw value
/// (<c>SeatForkNoninterferenceTests</c>).</para>
///
/// <para>Ids and stamps the copy made itself are left as they are: it makes them in an order the seat can
/// compute, from a source and a clock that start at fixed values.</para>
/// </summary>
internal sealed class SeatCanonicalForm
{
    /// <summary>Where the clock of a seat's copy starts: past every moment of the game it is made of, and the
    /// same for every game. A copy of a copy starts at the next multiple.</summary>
    internal const long ClockStart = 1L << 40;

    private readonly SeatFork _seat;
    private readonly SeatLives _lives;
    private readonly DeterministicIdSource _source;
    private readonly long _clockStart;
    private readonly long _setUp;

    private readonly HashSet<object> _seen = new(ReferenceEqualityComparer.Instance);
    private readonly List<(object Object, Shape Shape)> _found = [];
    private readonly List<(object Object, Shape Shape)> _toWrite = [];
    private readonly List<(Card Card, ObjectRef Name)> _cards = [];
    // Values the copy may share with the game: never written, replaced where they are held.
    private readonly HashSet<object> _sharedToReplace = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, object> _replaced = new(ReferenceEqualityComparer.Instance);
    // Sets and maps without an order of their own, met before what they hold was named.
    private readonly List<(object Object, Shape Shape)> _unordered = [];
    private readonly List<Action> _rehash = [];
    // What only a shared value holds is shared with it.
    private readonly HashSet<object> _shared = new(ReferenceEqualityComparer.Instance);
    private bool _inShared;
    private bool _sharedLate;
    // One build of a card's print for all cards that have it: two references to one say they are of one card.
    private readonly Dictionary<CardData.IPrintedCardBuild, CardData.IPrintedCardBuild> _builds = [];

    private readonly Dictionary<Guid, Guid> _ids = [];
    private readonly Dictionary<ObjectRef, Guid> _threads = [];
    private readonly Dictionary<long, long> _moments = [];
    private readonly List<long> _setUpMoments = [];

    private bool _writing;
    private bool _touched;
    private bool _changed;

    /// <param name="source">The copy's id source, which knows the ids it has handed out.</param>
    /// <param name="clockStart">Where the copy's clock started.</param>
    /// <param name="setUp">The moment the game was set up by: what was built before it was built in the order of
    /// the deck lists, which no seat may read.</param>
    internal SeatCanonicalForm(SeatFork seat, DeterministicIdSource source, long clockStart, long setUp)
    {
        (_seat, _lives, _source, _clockStart, _setUp) = (seat, seat.Lives, source, clockStart, setUp);
        // Who sits at the table is known to all of it, by name and by id.
        foreach (var player in seat.Game.Players) _ids[player.Id] = player.Id;
        _ids[Guid.Empty] = Guid.Empty;
    }

    internal static long ClockStartAfter(long now) => (now / ClockStart + 1) * ClockStart;

    internal void Apply(params object[] roots)
    {
        foreach (var player in _seat.Game.Players)
        foreach (var zone in GameStateCloner.ZoneTypes)
        foreach (var card in player.Zones.GetZone(zone).CardsView)
            See(card);
        foreach (var root in roots) See(root);

        for (int next = 0, waiting = 0; next < _found.Count || waiting < _unordered.Count;)
        {
            var (o, shape) = next < _found.Count ? _found[next++] : _unordered[waiting++];
            Discover(o, shape);
        }
        // Something was met as the copy's own before it was found in a shared value: look at all of it again.
        if (_sharedLate)
        {
            _toWrite.Clear();
            for (var i = 0; i < _found.Count; i++) Discover(_found[i].Object, _found[i].Shape);
            foreach (var (o, shape) in _unordered) Discover(o, shape);
        }

        OrderMoments();
        _writing = true;
        foreach (var (o, shape) in _toWrite) shape.Walk(o, this);
        foreach (var (card, name) in _cards) card.TakeSeatIdentity(name.CardId, name.Incarnation, StampOf(card));
        foreach (var again in _rehash) again();
    }

    private bool IsShared(object o, Shape shape) => shape.Shared || _shared.Contains(o);

    private void Discover(object o, Shape shape)
    {
        _touched = false;
        _inShared = IsShared(o, shape);
        shape.Walk(o, this);
        if (!_touched) return;
        if (_inShared) _sharedToReplace.Add(o);
        else _toWrite.Add((o, shape));
    }

    /// <summary>What the copy calls a live id, for whoever asked for the copy.</summary>
    internal IEnumerable<KeyValuePair<Guid, Guid>> Ids => _ids.Where(pair => pair.Key != pair.Value);

    /// <summary>What the copy calls <paramref name="live"/>.</summary>
    internal ObjectRef NameOf(ObjectRef live)
    {
        if (live.CardId == Guid.Empty || _source.HandedOut(live.CardId)) return live;
        var first = _lives.ThreadOf(live);
        if (!_threads.TryGetValue(first, out var id)) _threads.Add(first, id = _source.NextId());
        // Zero is an object that has been in no zone yet.
        return new(id, live.Incarnation - first.Incarnation + (first.Incarnation == 0 ? 0 : 1));
    }

    // ── What is met ─────────────────────────────────────────────────────

    private void See(object o)
    {
        var shape = Shape.Of(o.GetType());
        if (shape is null) return;
        var met = !_seen.Add(o);
        if (_inShared && !shape.Shared && _shared.Add(o))
        {
            if (o is Card or Players.Player or Game.Game)
                throw new SeatForkRefusedException(SeatForkRefusal.ReferenceType, "A value the copy shares with the game holds an object of the game.");
            _sharedLate |= met;
        }
        if (met) return;
        (shape.Unordered ? _unordered : _found).Add((o, shape));
        if (o is not Card card) return;
        var (id, name) = _seat.DepartedAs(card) is { } gone
            ? (Guid.Empty, NameOf(gone) with { Incarnation = NameOf(gone).Incarnation + 1 })
            : (card.InstanceId, NameOf(card.OwnObject));
        _cards.Add((card, name));
        // A card of no zone is known for what it was, or was made as it (SeatFork).
        if (card is Permanent { Zone: not ZoneType.None } permanent)
            permanent.TakeSeatPast(card.Zone != ZoneType.Battlefield && _lives.HasLeftTheBattlefield(card.Ref));
        if (IsSeenArriving(card)) Moment(card.Timestamp.Order);
        // A token or a face-down stand-in was made in front of everyone and is in one zone its whole life, so a
        // bare id of it is that object. The bare id of any other card does not say which object it means
        // (CR 400.7): it is given a name of its own, never the one the card has now.
        if (id != Guid.Empty && (card is ManifestedCreature || card is Permanent { IsToken: true })) _ids.TryAdd(id, name.CardId);
    }

    // CR 400.2, 401.2. When a card came to a hidden zone is not known of one that is seen there now.
    private bool IsSeenArriving(Card card) =>
        card.Zone is not (ZoneType.Library or ZoneType.Sideboard) && (card.Zone != ZoneType.Hand || card.Owner == _seat.Viewer);

    private Timestamp StampOf(Card card) => IsSeenArriving(card) ? TimestampAuthority.Recounted(NewMoment(card.Timestamp.Order)) : default;

    private void Name(ref Guid id)
    {
        if (id == Guid.Empty || _source.HandedOut(id)) return;
        if (!_ids.TryGetValue(id, out var name)) _ids.Add(id, name = _source.NextId());
        Put(ref id, name);
    }

    private void Name(ref ObjectRef one)
    {
        if (one.CardId != Guid.Empty) Put(ref one, NameOf(one));
    }

    private void Put<T>(ref T place, T value)
    {
        _touched = true;
        if (!_writing || EqualityComparer<T>.Default.Equals(place, value)) return;
        place = value;
        _changed = true;
    }

    // ── Moments (CR 613.7) ──────────────────────────────────────────────

    private bool FromTheGame(long order) => order > 0 && order < _clockStart;

    private void Moment(long order)
    {
        if (_writing || !FromTheGame(order) || !_moments.TryAdd(order, 0)) return;
        if (order <= _setUp) _setUpMoments.Add(order);
    }

    // What was built with the decks takes its place from the copy, what came later from the order it came in.
    private void OrderMoments()
    {
        var place = 0L;
        foreach (var order in _setUpMoments) _moments[order] = ++place;
        foreach (var order in _moments.Keys.Where(order => order > _setUp).Order().ToArray()) _moments[order] = ++place;
    }

    private long NewMoment(long order) => FromTheGame(order) ? _moments[order] : order;

    private void Name(ref Timestamp stamp)
    {
        if (!FromTheGame(stamp.Order)) return;
        Moment(stamp.Order);
        Put(ref stamp, _writing ? TimestampAuthority.Recounted(NewMoment(stamp.Order)) : stamp);
    }

    private void Name(ref DateTime time)
    {
        if (time == default) return;
        // The time of day something was done at is no part of the game.
        if (time.Year != LogicalClock.Epoch.Year)
        {
            Put(ref time, default);
            return;
        }
        var order = (time - LogicalClock.Epoch).Ticks;
        if (!FromTheGame(order)) return;
        Moment(order);
        Put(ref time, _writing ? LogicalClock.Epoch.AddTicks(NewMoment(order)) : time);
    }

    // ── References ──────────────────────────────────────────────────────

    private static void Reference<T>(ref T place, SeatCanonicalForm form)
        where T : class
    {
        if (place is not { } o) return;
        if (!form._writing)
        {
            form.See(o);
            // Whether it is replaced is known once it has been walked.
            if (Shape.Of(o.GetType()) is { } held && (form._inShared || form.IsShared(o, held))) form._touched = true;
            return;
        }
        if (Shape.Of(o.GetType()) is { } shape && form.Replacement(o, shape) is T other && !ReferenceEquals(other, o))
        {
            place = other;
            form._changed = true;
        }
    }

    private object Replacement(object o, Shape shape)
    {
        if (!_sharedToReplace.Contains(o)) return o;
        if (_replaced.TryGetValue(o, out var made)) return made;
        _replaced.Add(o, o);
        var outside = _changed;
        _changed = false;
        made = shape.Rewritten(o, this);
        if (!_changed) made = o;
        _changed = outside;
        _replaced[o] = made;
        return made;
    }

    // ── How each type is walked ─────────────────────────────────────────

    private delegate void Step<T>(ref T value, SeatCanonicalForm form);

    private static class Of<T>
    {
        internal static readonly Step<T>? Step = (Step<T>?)StepFor(typeof(T));
    }

    // Whether a set or a map finds it by something this form changes.
    private static bool IsFoundByValue<T>(T key) => typeof(T).IsValueType ? Of<T>.Step is not null
        : key is not null && Shape.Of(key.GetType()) is { } shape && (shape.Shared || shape.HasValueEquality);

    private static void Through<T>(ref T value, SeatCanonicalForm form) => Of<T>.Step!(ref value, form);

    private static MethodInfo Own(string name) =>
        typeof(SeatCanonicalForm).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!;

    private static Delegate? StepFor(Type t)
    {
        if (!HasStep(t)) return null;
        if (t == typeof(Guid)) return (Step<Guid>)(static (ref Guid v, SeatCanonicalForm f) => f.Name(ref v));
        if (t == typeof(ObjectRef)) return (Step<ObjectRef>)(static (ref ObjectRef v, SeatCanonicalForm f) => f.Name(ref v));
        if (t == typeof(Timestamp)) return (Step<Timestamp>)(static (ref Timestamp v, SeatCanonicalForm f) => f.Name(ref v));
        if (t == typeof(DateTime)) return (Step<DateTime>)(static (ref DateTime v, SeatCanonicalForm f) => f.Name(ref v));
        var step = typeof(Step<>).MakeGenericType(t);
        if (!t.IsValueType) return Own(nameof(Reference)).MakeGenericMethod(t).CreateDelegate(step);
        if (IsGeneric(t, typeof(ImmutableArray<>)))
            return Own(nameof(Elements)).MakeGenericMethod(t.GetGenericArguments()).CreateDelegate(step);
        var method = new DynamicMethod($"Seat_{t.Name}", null, [t.MakeByRefType(), typeof(SeatCanonicalForm)],
            typeof(SeatCanonicalForm).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        foreach (var field in FieldsOf(t))
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldflda, field);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Call, Own(nameof(Through)).MakeGenericMethod(field.FieldType));
        }
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate(step);
    }

    // The array inside may be the live game's: it is replaced, not written.
    private static void Elements<T>(ref ImmutableArray<T> value, SeatCanonicalForm form)
    {
        if (value.IsDefaultOrEmpty) return;
        if (!form._writing)
        {
            for (var i = 0; i < value.Length; i++)
            {
                var item = value[i];
                Through(ref item, form);
            }
            return;
        }
        var outside = form._changed;
        form._changed = false;
        var copy = value.ToArray();
        for (var i = 0; i < copy.Length; i++) Through(ref copy[i], form);
        if (form._changed) value = ImmutableCollectionsMarshal.AsImmutableArray(copy);
        form._changed |= outside;
    }

    private static readonly ConcurrentDictionary<Type, bool> Plain = new();

    /// <summary>Nothing of the game can be reached through it: a plain value, a definition, the card pool, the
    /// runtime's own objects, and any closed type that holds only such.</summary>
    private static bool IsPlain(Type t) => IsPlain(t, []);

    // A type that can hold itself is not plain, from whichever type of the circle the question comes.
    private static bool IsPlain(Type t, HashSet<Type> judging)
    {
        if (Plain.TryGetValue(t, out var known)) return known;
        if (!judging.Add(t)) return false;
        var plain = Judge(t);
        judging.Remove(t);
        return Plain[t] = plain;

        bool Judge(Type t)
        {
            if (t.IsPrimitive || t.IsEnum || t.IsPointer || t.IsByRefLike || t == typeof(string) || t == typeof(decimal)
                || t == typeof(TimeSpan) || t == typeof(DateTimeOffset)) return true;
            if (t == typeof(Guid) || t == typeof(ObjectRef) || t == typeof(Timestamp) || t == typeof(DateTime)) return false;
            if (PlainBases.Any(b => b.IsAssignableFrom(t)) || IsComparer(t) || IsGeneric(t, typeof(ConditionalWeakTable<,>))) return true;
            if (t.IsArray) return IsPlain(t.GetElementType()!, judging);
            // By what it is a collection of: the nodes of an immutable map are the runtime's, and hold it all.
            if (t.IsGenericType && t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true && typeof(IEnumerable).IsAssignableFrom(t)
                && !t.GetGenericArguments().All(argument => IsPlain(argument, judging))) return false;
            if (t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true && !IsWalkedSystemType(t)) return !t.IsInterface && t != typeof(object) && !t.IsAbstract;
            // Open to a subclass: judged by what it holds at run time.
            if (t.IsInterface || !t.IsSealed && !t.IsValueType) return false;
            return AllFields(t).All(f => IsPlain(f.FieldType, judging));
        }
    }

    private static readonly Type[] PlainBases =
    [
        typeof(CardData.ICardRepository), typeof(ValueObjects.ManaCost), typeof(Dungeons.DungeonDefinition),
        typeof(Definitions.IDefinitionData), typeof(MemberInfo), typeof(Module), typeof(Assembly),
        typeof(System.Text.RegularExpressions.Regex), typeof(System.Globalization.CultureInfo),
        typeof(Random.GameRandom), typeof(ILogicalClock), typeof(IDeterministicIdSource),
        // Its keys are cards, not objects (CR 903.3): SeatFork.Redesignate.
        typeof(CommanderState),
    ];

    private static bool IsComparer(Type t) =>
        t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true && !t.IsInterface
        && t.GetInterfaces().Any(i => IsGeneric(i, typeof(IEqualityComparer<>)) || IsGeneric(i, typeof(IComparer<>)));

    private static bool IsWalkedSystemType(Type t) =>
        typeof(Delegate).IsAssignableFrom(t) || typeof(IEnumerable).IsAssignableFrom(t) || t.IsValueType
        || t.Name.StartsWith("Tuple`", StringComparison.Ordinal) || t.Name.StartsWith("Lazy`", StringComparison.Ordinal)
        || t.Name.StartsWith("LinkedListNode`", StringComparison.Ordinal)
        || IsGeneric(t, typeof(StrongBox<>));

    private static bool HasStep(Type t) => !IsPlain(t);

    private static bool IsGeneric(Type t, Type definition) => t.IsGenericType && t.GetGenericTypeDefinition() == definition;

    private static IEnumerable<FieldInfo> AllFields(Type t)
    {
        for (var c = t; c is not null && c != typeof(object) && c != typeof(ValueType); c = c.BaseType)
            foreach (var f in c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                yield return f;
    }

    private static IEnumerable<FieldInfo> FieldsOf(Type t) => AllFields(t).Where(f => HasStep(f.FieldType)
        // What a card is called is settled for all of them together.
        && !(f.DeclaringType == typeof(Card) && f.Name is "<InstanceId>k__BackingField" or "<Timestamp>k__BackingField"));

    /// <summary>A value that cannot change, which the copy may hold together with the game: every field is set
    /// once and holds a plain or another such value.</summary>
    private static bool IsSharedValue(Type t) =>
        SimRebinder.IsLeaf(t) || (t.IsSealed || t.IsValueType) && typeof(IEquatable<>).MakeGenericType(t).IsAssignableFrom(t)
            && AllFields(t).All(f => f.IsInitOnly && (IsPlain(f.FieldType) || IsImmutableCollection(f.FieldType)
                || f.FieldType.IsValueType || f.FieldType.IsSealed && f.FieldType != t && IsSharedValue(f.FieldType)));

    private static bool IsImmutableCollection(Type t) =>
        t.IsGenericType && t.Namespace == "System.Collections.Immutable" && t.Name.StartsWith("Immutable", StringComparison.Ordinal);

    private abstract class Shape
    {
        private static readonly ConcurrentDictionary<Type, Shape?> Known = new();

        /// <summary>It may be the live game's as well: replaced where it is held, never written.</summary>
        internal virtual bool Shared => false;

        /// <summary>The order it is read in says nothing: walked once everything else has been named.</summary>
        internal virtual bool Unordered => false;

        internal virtual bool HasValueEquality => false;

        internal abstract void Walk(object o, SeatCanonicalForm form);

        internal virtual object Rewritten(object o, SeatCanonicalForm form) => throw new NotSupportedException(o.GetType().Name);

        internal static Shape? Of(Type t) => Known.GetOrAdd(t, static type => Make(type));

        private static Shape? Make(Type t)
        {
            if (IsPlain(t)) return null;
            if (typeof(Delegate).IsAssignableFrom(t)) return new Closure();
            if (typeof(CardData.IPrintedCardBuild).IsAssignableFrom(t)) return new PrintedBuild();
            Type? shape = null;
            if (t.IsSZArray) shape = typeof(ArrayOf<>);
            else if (IsGeneric(t, typeof(List<>))) shape = typeof(ListOf<>);
            else if (IsGeneric(t, typeof(HashSet<>))) shape = typeof(SetOf<>);
            else if (IsGeneric(t, typeof(Dictionary<,>))) shape = typeof(MapOf<,>);
            else if (IsGeneric(t, typeof(ImmutableList<>))) shape = typeof(FixedListOf<>);
            else if (IsGeneric(t, typeof(ImmutableHashSet<>))) shape = typeof(FixedSetOf<>);
            else if (IsGeneric(t, typeof(ImmutableDictionary<,>))) shape = typeof(FixedMapOf<,>);
            if (shape is null)
                return t.IsArray || t.Name.StartsWith("Concurrent", StringComparison.Ordinal) || t.Name.StartsWith("Sorted", StringComparison.Ordinal)
                    || IsImmutableCollection(t) && !t.IsValueType
                    ? throw new SeatForkRefusedException(SeatForkRefusal.ReferenceType, $"{t.Name} has no canonical form.")
                    : new Fields(t);
            Type[] arguments = t.IsArray ? [t.GetElementType()!] : t.GetGenericArguments();
            return arguments.Any(HasStep) ? (Shape)Activator.CreateInstance(shape.MakeGenericType(arguments))! : null;
        }
    }

    private sealed class Fields : Shape
    {
        private static readonly Func<object, object> Copied = (Func<object, object>)typeof(object)
            .GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate(typeof(Func<object, object>));

        private readonly Action<object, SeatCanonicalForm> _walk;

        internal Fields(Type t)
        {
            Shared = IsSharedValue(t);
            HasValueEquality = t.GetMethod(nameof(GetHashCode), Type.EmptyTypes)!.DeclaringType != typeof(object);
            var method = new DynamicMethod($"Seat_{t.Name}", null, [typeof(object), typeof(SeatCanonicalForm)],
                typeof(SeatCanonicalForm).Module, skipVisibility: true);
            var il = method.GetILGenerator();
            foreach (var field in FieldsOf(t))
            {
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(t.IsValueType ? OpCodes.Unbox : OpCodes.Castclass, t);
                il.Emit(OpCodes.Ldflda, field);
                il.Emit(OpCodes.Ldarg_1);
                il.Emit(OpCodes.Call, Own(nameof(Through)).MakeGenericMethod(field.FieldType));
            }
            il.Emit(OpCodes.Ret);
            _walk = method.CreateDelegate<Action<object, SeatCanonicalForm>>();
        }

        internal override bool Shared { get; }
        internal override bool HasValueEquality { get; }

        internal override void Walk(object o, SeatCanonicalForm form) => _walk(o, form);

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var copy = Copied(o);
            _walk(copy, form);
            return copy;
        }
    }

    private sealed class PrintedBuild : Shape
    {
        internal override bool Shared => true;
        internal override void Walk(object o, SeatCanonicalForm form) => form._touched = true;

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var build = (CardData.IPrintedCardBuild)o;
            if (form._builds.TryAdd(build, build)) return build;
            form._changed = true;
            return form._builds[build];
        }
    }

    private sealed class Closure : Shape
    {
        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var code = (Delegate)o;
            if (!code.HasSingleTarget || code.Target is not { } target) return o;
            Reference(ref target, form);
            return form._changed ? Delegate.CreateDelegate(o.GetType(), target, code.Method) : o;
        }

        internal override void Walk(object o, SeatCanonicalForm form)
        {
            if (form._writing) return;
            var code = (Delegate)o;
            if (code.HasSingleTarget)
            {
                if (code.Target is { } target) form.See(target);
                return;
            }
            foreach (var part in code.GetInvocationList())
                if (part.Target is { } target) form.See(target);
        }
    }

    private sealed class ArrayOf<T> : Shape
    {
        internal override void Walk(object o, SeatCanonicalForm form)
        {
            // Not a span: an array of a class can hold an array of its subclass.
            var items = (T[])o;
            for (var i = 0; i < items.Length; i++)
            {
                var item = items[i];
                Through(ref item, form);
                if (form._writing) items[i] = item;
            }
        }

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var copy = ((T[])o).Clone();
            Walk(copy, form);
            return copy;
        }
    }

    private sealed class ListOf<T> : Shape
    {
        internal override void Walk(object o, SeatCanonicalForm form)
        {
            foreach (ref var item in CollectionsMarshal.AsSpan((List<T>)o)) Through(ref item, form);
        }

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var copy = new List<T>((List<T>)o);
            Walk(copy, form);
            return copy;
        }
    }

    private sealed class SetOf<T> : Shape
    {
        internal override void Walk(object o, SeatCanonicalForm form)
        {
            var set = (HashSet<T>)o;
            if (!form._writing)
            {
                foreach (var item in set)
                {
                    var one = item;
                    Through(ref one, form);
                }
                return;
            }
            if (set.Comparer is ReferenceEqualityComparer || !set.Any(IsFoundByValue)) return;
            form._rehash.Add(() =>
            {
                var items = set.ToArray();
                set.Clear();
                foreach (ref var item in items.AsSpan())
                {
                    Through(ref item, form);
                    set.Add(item);
                }
            });
        }

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var set = (HashSet<T>)o;
            var copy = new HashSet<T>(set.Count, set.Comparer);
            foreach (var item in set)
            {
                var one = item;
                Through(ref one, form);
                copy.Add(one);
            }
            return copy;
        }
    }

    private sealed class MapOf<TKey, TValue> : Shape
        where TKey : notnull
    {
        internal override void Walk(object o, SeatCanonicalForm form)
        {
            var map = (Dictionary<TKey, TValue>)o;
            if (!form._writing)
            {
                foreach (var (key, value) in map)
                {
                    var (one, held) = (key, value);
                    if (Of<TKey>.Step is { } name) name(ref one, form);
                    if (Of<TValue>.Step is { } walk) walk(ref held, form);
                }
                return;
            }
            if (map.Comparer is ReferenceEqualityComparer || !map.Keys.Any(IsFoundByValue))
            {
                if (Of<TValue>.Step is null) return;
                foreach (var key in map.Keys) Through(ref CollectionsMarshal.GetValueRefOrNullRef(map, key), form);
                return;
            }
            form._rehash.Add(() =>
            {
                var entries = map.ToArray();
                map.Clear();
                foreach (var (key, value) in entries)
                {
                    var (one, held) = (key, value);
                    Through(ref one, form);
                    if (Of<TValue>.Step is { } walk) walk(ref held, form);
                    map.Add(one, held);
                }
            });
        }

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var map = (Dictionary<TKey, TValue>)o;
            var copy = new Dictionary<TKey, TValue>(map.Count, map.Comparer);
            foreach (var (key, value) in map)
            {
                var (one, held) = (key, value);
                if (Of<TKey>.Step is { } name) name(ref one, form);
                if (Of<TValue>.Step is { } walk) walk(ref held, form);
                copy.Add(one, held);
            }
            return copy;
        }
    }

    private sealed class FixedListOf<T> : Shape
    {
        internal override bool Shared => true;

        internal override void Walk(object o, SeatCanonicalForm form)
        {
            foreach (var item in (ImmutableList<T>)o)
            {
                var one = item;
                Through(ref one, form);
            }
        }

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var items = ((ImmutableList<T>)o).ToArray();
            foreach (ref var item in items.AsSpan()) Through(ref item, form);
            return ImmutableList.Create(items);
        }
    }

    private sealed class FixedSetOf<T> : Shape
    {
        internal override bool Shared => true;
        internal override bool Unordered => true;

        internal override void Walk(object o, SeatCanonicalForm form)
        {
            foreach (var item in form.Ordered((ImmutableHashSet<T>)o, item => item))
            {
                var one = item;
                Through(ref one, form);
            }
        }

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var set = (ImmutableHashSet<T>)o;
            var items = form.Ordered(set, item => item).ToArray();
            foreach (ref var item in items.AsSpan()) Through(ref item, form);
            return ImmutableHashSet.Create(set.KeyComparer, items);
        }
    }

    private sealed class FixedMapOf<TKey, TValue> : Shape
        where TKey : notnull
    {
        internal override bool Shared => true;
        internal override bool Unordered => true;

        internal override void Walk(object o, SeatCanonicalForm form) => Entries(o, form).Count();

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var map = (ImmutableDictionary<TKey, TValue>)o;
            return ImmutableDictionary.CreateRange(map.KeyComparer, map.ValueComparer, Entries(o, form).ToArray());
        }

        private static IEnumerable<KeyValuePair<TKey, TValue>> Entries(object o, SeatCanonicalForm form)
        {
            foreach (var (key, value) in form.Ordered((ImmutableDictionary<TKey, TValue>)o, pair => pair.Key, toldApart: true))
            {
                var (one, held) = (key, value);
                if (Of<TKey>.Step is { } name) name(ref one, form);
                if (Of<TValue>.Step is { } walk) walk(ref held, form);
                yield return new(one, held);
            }
        }
    }

    // By the names already given, then by when all saw the object leave. What has neither is told apart by nothing
    // else in the copy; where what is kept with it would tell it apart, the order it is read in would be the order
    // of the game's own ids, so there is no copy.
    private T[] Ordered<T, TKey>(IEnumerable<T> items, Func<T, TKey> key, bool toldApart = false)
    {
        var named = items.Select(item => (Item: item, Key: KnownName(key(item)))).OrderBy(pair => pair.Key).ToArray();
        if (toldApart)
            for (var i = 1; i < named.Length; i++)
                if (named[i].Key is { Item1: 2 } same && same == named[i - 1].Key)
                    throw new SeatForkRefusedException(SeatForkRefusal.ReferenceType, "Two objects are told apart by their ids alone.");
        return Array.ConvertAll(named, pair => pair.Item);
    }

    private (int, Guid, int) KnownName(object? value) => value switch
    {
        ObjectRef one when _source.HandedOut(one.CardId) => (0, one.CardId, one.Incarnation),
        ObjectRef one when _lives.ThreadOf(one) is var first => _threads.TryGetValue(first, out var name)
            ? (0, name, one.Incarnation - first.Incarnation)
            : _lives.LeftAs(one) is { } left ? (1, default, left) : (2, default, one.Incarnation - first.Incarnation),
        Guid id => _ids.TryGetValue(id, out var name) ? (0, name, 0) : (2, default, 0),
        Card card => (0, NameOf(card.Ref).CardId, 0),
        _ => (3, default, 0),
    };
}

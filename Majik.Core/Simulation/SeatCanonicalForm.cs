using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;

namespace Majik.Core.Simulation;

/// <summary>
/// CR 400.2, 400.7, 401.2, 613.7 — every identity and every moment a copy of a game took from that game, replaced
/// by one that follows from the copy itself (#6031). An id the game gave sums up everything built before it, a
/// count of moves sums up where a card has been, a timestamp sums up both and a seat's id is made of the shuffle
/// seed, so each says something of what a seat cannot see.
///
/// <list type="bullet">
///   <item><description>An id gets a new one as it is first met, the seats first, then the cards as they lie in the
///   zones. References to one id stay references to one id.</description></item>
///   <item><description>A card's moves are counted again from its first object the copy names: two objects that
///   were one move apart still are, and two that were further apart are two apart (CR 400.7).</description></item>
///   <item><description>Moments keep their order and their ties (CR 613.7). What the decks were built with takes its
///   place from the copy, which is no order of a deck list.</description></item>
///   <item><description>A card's replay slots are numbered again, the places of the cards in the deck lists are
///   dropped, and what the players were dealt is written in an order of its own.</description></item>
/// </list>
///
/// <para>The copy is walked once, from its players and zones and then from the game, through every field of every
/// object. No type that holds an identity is listed here: a field added later is renamed with the rest. What
/// cannot be renamed throws.</para>
///
/// <para>Only a copy nobody runs is renamed. What can change in a copy is the copy's own, and is written where it
/// lies. What the copy may share with the game it was made of is never written but replaced where it is held: a
/// type the copy path does not copy (<see cref="SimRebinder.Classify"/>) and everything only it holds, and what a
/// copy may be handed as it is because nothing writes it — a record, a closure's locals, an array, an immutable
/// collection.</para>
/// </summary>
internal sealed class SeatCanonicalForm
{
    /// <summary>The moments of a renamed copy are counted from here: past every moment of the game it is made of,
    /// and the same for every game. A copy of a renamed copy, renamed again, counts from the next
    /// multiple.</summary>
    private const long ClockSpan = 1L << 40;

    private readonly Game.Game _game;
    private readonly DeterministicIdSource _names;
    private readonly long _base;
    private readonly long _setUp;

    private readonly HashSet<object> _seen;
    private readonly List<(object Object, Shape Shape)> _found;
    private readonly List<(object Object, Shape Shape)> _toWrite = new(512);
    private readonly List<Card> _cards = [];
    private readonly List<(TriggeredAbility Ability, Card Card, int Slot)> _slots = [];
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

    private readonly Dictionary<Guid, Guid> _ids = new(512);
    private readonly HashSet<Guid> _given = new(512);
    // A face of a card counts its moves on from the card, and hands the count back (Card.ContinueIncarnation).
    private readonly Dictionary<Guid, Guid> _faceOf = [];
    private readonly HashSet<(Guid Card, int Incarnation)> _moved = new(256);
    private readonly Dictionary<(Guid Card, int Incarnation), int> _counts = new(256);
    private readonly Dictionary<long, long> _moments = new(256);
    private readonly List<long> _setUpMoments = [];
    private GameRandom? _random;

    private bool _writing;
    private bool _touched;
    private bool _changed;

    private SeatCanonicalForm(Game.Game game, DeterministicIdSource names, long clockNow)
    {
        _game = game;
        _names = names;
        // Sized for the cards it holds, so that a large board does not grow the two twice over.
        var cards = 0;
        foreach (var player in game.Players)
        foreach (var zone in GameStateCloner.ZoneTypes)
            cards += player.Zones.GetZone(zone).RetainedCardsView.Count;
        _seen = new(1024 + 16 * cards, ReferenceEqualityComparer.Instance);
        _found = new(1024 + 16 * cards);
        _base = (clockNow / ClockSpan + 1) * ClockSpan;
        _setUp = game.SetUpEnds;
    }

    /// <summary>
    /// Give <paramref name="copy"/>, a copy of a game that nobody runs, its own identities for everything, and tell
    /// the caller what each id is called now. The caller keeps that to itself: nothing in the copy holds it. The
    /// cards and players stay the same objects.
    /// </summary>
    internal static IReadOnlyDictionary<Guid, Guid> Apply(Game.Game copy)
    {
        ArgumentNullException.ThrowIfNull(copy);
        if (copy.CopyIdSource is not (DeterministicIdSource or KeyedIdSource) || copy.Clock is not LogicalClock clock)
            throw new InvalidOperationException("Only a copy of a game is renamed.");

        using var scope = copy.EnterScope();
        var ids = copy.CopyIdSource as DeterministicIdSource;
        var names = (ids ?? DeterministicIdSource.ForACopyOfNoSource()).ForNames();
        var form = new SeatCanonicalForm(copy, names, clock.Now);
        form.Run();
        if (ids is not null) ids.GoOnFrom(names);
        else copy.UseCanonicalCopyIds(names);
        clock.GoOnFrom(form._base + form._moments.Count);
        copy.SetUpEnds = 0;
        return form._ids;
    }

    private void Run()
    {
        _game.ReplayInstances.Clear();
        foreach (var player in _game.Players) Named(player.Id);
        foreach (var player in _game.Players)
        foreach (var zone in GameStateCloner.ZoneTypes)
        // CR 702.26d: name every object the battlefield holds, in retained order.
        foreach (Card card in player.Zones.GetZone(zone).RetainedCardsView)
            See(card);
        NameRepeatedEntries();
        See(_game);

        for (int next = 0, waiting = 0; next < _found.Count || waiting < _unordered.Count;)
        {
            var (o, shape) = next < _found.Count ? _found[next++] : _unordered[waiting++];
            Discover(o, shape);
        }
        // Something was met as the copy's own before it was found in a shared value: look at all of it again,
        // until nothing more is found to be shared.
        while (_sharedLate)
        {
            _sharedLate = false;
            _toWrite.Clear();
            for (var i = 0; i < _found.Count; i++) Discover(_found[i].Object, _found[i].Shape);
            foreach (var (o, shape) in _unordered) Discover(o, shape);
        }

        OrderMoments();
        CountObjects();
        _writing = true;
        foreach (var (o, shape) in _toWrite) shape.Walk(o, this);
        Renumber();
        foreach (var again in _rehash) again();
    }

    // CR 603.3 — a repeat firing's stack entry is named after its ability (StackEntryIds), and stays so.
    private void NameRepeatedEntries()
    {
        var stack = _game.Services.Stack;
        if (stack.Count == 0) return;
        var entries = stack.GetEntryIds();
        var objects = stack.GetAll().ToArray();
        for (var i = 0; i < objects.Length; i++)
        {
            var (entry, ability) = (entries[i], objects[i].Id);
            if (entry == ability || _ids.ContainsKey(entry)) continue;
            var name = Stack.StackEntryIds.RenameRepeat(ability, entry, Named(ability));
            _ids.Add(entry, name);
            _given.Add(name);
        }
    }

    private void Discover(object o, Shape shape)
    {
        _touched = false;
        _inShared = shape.Shared || _shared.Contains(o);
        shape.Walk(o, this);
        if (!_touched) return;
        if (_inShared || shape.ReplacedOnly) _sharedToReplace.Add(o);
        else _toWrite.Add((o, shape));
    }

    // ── What is met ─────────────────────────────────────────────────────

    private void See(object o)
    {
        var shape = Shape.Of(o.GetType());
        if (shape is null) return;
        var met = !_seen.Add(o);
        // An object of the game is the copy's own wherever it is held from.
        if (_inShared && !shape.Shared && !shape.OfTheGame && _shared.Add(o)) _sharedLate |= met;
        if (met) return;
        if (shape.OfTheGame) Check(o);
        (shape.Unordered ? _unordered : _found).Add((o, shape));
        switch (o)
        {
            case Card card:
                Meet(card);
                break;
            case TriggeredAbility { ReplayTriggerSlot: { } slot, Source: Card source } ability:
                _slots.Add((ability, source.NamedBy, slot));
                break;
        }
    }

    // A copy that reaches the game it was made of would have that game renamed under it.
    private void Check(object o)
    {
        var game = o switch
        {
            Card card => card.Owner?.Game,
            Player player => player.Game,
            Game.Game one => one,
            _ => null,
        };
        if (game is not null && game != _game)
            throw new InvalidOperationException($"The copy holds a {o.GetType().Name} of another game.");
    }

    private void Meet(Card card)
    {
        // Until then its behaviour is the game's own objects, which are not the copy's to write.
        card.MaterializeBehaviour();
        Named(card.InstanceId);
        var first = card;
        while (first.BackFaceOf is { } face) first = face;
        if (first != card) _faceOf[card.InstanceId] = first.InstanceId;
        Moved(card.InstanceId, card.OwnMoves);
        Moment(card.Timestamp.Order);
        _cards.Add(card);
    }

    // ── Ids and objects (CR 400.7) ──────────────────────────────────────

    private Guid Named(Guid id)
    {
        if (id == Guid.Empty || _given.Contains(id)) return id;
        if (!_ids.TryGetValue(id, out var name))
        {
            _ids.Add(id, name = _names.NextId());
            _given.Add(name);
        }
        return name;
    }

    private void Name(ref Guid id)
    {
        var name = Named(id);
        if (name != id) Put(ref id, name);
    }

    private void Moved(Guid card, int incarnation)
    {
        // Zero is an object that has been in no zone yet.
        if (incarnation != 0) _moved.Add((card, incarnation));
    }

    private void Name(ref ObjectRef one)
    {
        if (one.CardId == Guid.Empty || _given.Contains(one.CardId)) return;
        var card = Named(one.CardId);
        if (!_writing) Moved(one.CardId, one.Incarnation);
        var count = _writing && one.Incarnation != 0 ? _counts[(FirstFace(one.CardId), one.Incarnation)] : 0;
        Put(ref one, new(card, count));
    }

    private Guid FirstFace(Guid card) => _faceOf.GetValueOrDefault(card, card);

    private void CountObjects()
    {
        var last = (Card: Guid.Empty, Incarnation: 0);
        var count = 0;
        foreach (var one in _moved.Select(one => (Card: FirstFace(one.Card), one.Incarnation)).Distinct().Order())
        {
            count = one.Card != last.Card ? 1 : count + Math.Min(2, one.Incarnation - last.Incarnation);
            _counts.Add(one, count);
            last = one;
        }
    }

    private int CountOf(Card card) =>
        card.OwnMoves == 0 ? 0 : _counts[(FirstFace(card.InstanceId), card.OwnMoves)];

    // The cards' own identities, and the slots their triggered abilities are told apart by.
    private void Renumber()
    {
        var next = new Dictionary<Card, int>(ReferenceEqualityComparer.Instance);
        var numbers = new Dictionary<(Card, int), int>();
        foreach (var (_, card, slot) in _slots.OrderBy(one => one.Slot))
        {
            if (numbers.ContainsKey((card, slot))) continue;
            var number = next.GetValueOrDefault(card);
            numbers.Add((card, slot), number);
            next[card] = number + 1;
        }
        foreach (var (ability, card, slot) in _slots) ability.RenumberReplaySlot(numbers[(card, slot)]);

        // Read every card before any is written: a count is found by the card's old id.
        var cards = _cards.Select(card => (Card: card, Count: CountOf(card))).ToArray();
        foreach (var (card, count) in cards)
            card.Rename(Named(card.InstanceId), count,
                TimestampAuthority.Recounted(NewMoment(card.Timestamp.Order)), next.GetValueOrDefault(card));
    }

    private void Put<T>(ref T place, T value)
    {
        _touched = true;
        if (!_writing || EqualityComparer<T>.Default.Equals(place, value)) return;
        place = value;
        _changed = true;
    }

    // ── Moments (CR 613.7) ──────────────────────────────────────────────

    // Past the base it has been counted already, or is no moment at all (CR 614.12, long.MaxValue).
    private bool FromTheGame(long order) => order > 0 && order < _base;

    private void Moment(long order)
    {
        if (_writing || !FromTheGame(order) || !_moments.TryAdd(order, 0)) return;
        if (order <= _setUp) _setUpMoments.Add(order);
    }

    // What was built with the decks takes its place from the copy, what came later from the order it came in.
    private void OrderMoments()
    {
        var place = _base;
        foreach (var order in _setUpMoments) _moments[order] = ++place;
        foreach (var order in _moments.Keys.Where(order => order > _setUp).Order().ToArray()) _moments[order] = ++place;
    }

    private long NewMoment(long order) => FromTheGame(order) ? _moments[order] : order;

    private void Name(ref Timestamp stamp)
    {
        if (!FromTheGame(stamp.Order)) return;
        Moment(stamp.Order);
        Put(ref stamp, _writing ? TimestampAuthority.Recounted(NewMoment(stamp.Order)) : default);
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
        Put(ref time, _writing ? LogicalClock.Epoch.AddTicks(NewMoment(order)) : default);
    }

    // CR 401.2 — a random source of the game gives the order of its libraries. The copy's sources start the same
    // for every game; whoever runs the copy gives it the source it is to use.
    private GameRandom Random => _random ??= new GameRandom(0);

    // ── References ──────────────────────────────────────────────────────

    private static void Reference<T>(ref T place, SeatCanonicalForm form)
        where T : class
    {
        if (place is not { } o) return;
        if (!form._writing)
        {
            form.See(o);
            // Whether it is replaced is known once it has been walked.
            if (Shape.Of(o.GetType()) is { } held
                && (held.Shared || held.ReplacedOnly || form._shared.Contains(o) || form._inShared && !held.OfTheGame))
                form._touched = true;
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

    // Whether a set or a map finds it by something this form changes, or holds one that is to be replaced.
    private bool IsFoundByValue<T>(T key) => typeof(T).IsValueType ? Of<T>.Step is not null
        : key is not null && Shape.Of(key.GetType()) is { } shape && (shape.HasValueEquality || _sharedToReplace.Contains(key));

    private static void Through<T>(ref T value, SeatCanonicalForm form) => Of<T>.Step?.Invoke(ref value, form);

    private static MethodInfo Own(string name) =>
        typeof(SeatCanonicalForm).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!;

    private static Delegate? StepFor(Type t)
    {
        if (IsPlain(t)) return null;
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

    // The array inside may be the game's: it is replaced, not written.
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

    /// <summary>No identity can be reached through it: a plain value, print data, the card pool, the runtime's
    /// own objects, and any closed type that holds only such.</summary>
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
            // A random source holds no id, and gives the order of the libraries (CR 401.2).
            if (t == typeof(Guid) || t == typeof(ObjectRef) || t == typeof(Timestamp) || t == typeof(DateTime)
                || t == typeof(GameRandom)) return false;
            if (PlainBases.Any(b => b.IsAssignableFrom(t)) || IsComparer(t)) return true;
            if (t.IsArray) return IsPlain(t.GetElementType()!, judging);
            var ofTheRuntime = t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true;
            // By what it is a collection of: the nodes of an immutable map are the runtime's, and hold it all.
            if (ofTheRuntime && t.IsGenericType && typeof(IEnumerable).IsAssignableFrom(t)
                && !t.GetGenericArguments().All(argument => IsPlain(argument, judging))) return false;
            // The tables that hold what a side table or a weak reference was given.
            if (IsGeneric(t, typeof(ConditionalWeakTable<,>)) || IsGeneric(t, typeof(WeakReference<>)) || t == typeof(WeakReference))
                return t.IsGenericType && t.GetGenericArguments().All(argument => IsPlain(argument, judging));
            if (ofTheRuntime && !IsWalkedSystemType(t)) return !t.IsInterface && t != typeof(object) && !t.IsAbstract;
            // Open to a subclass: judged by what it holds at run time.
            if (t.IsInterface || !t.IsSealed && !t.IsValueType) return false;
            return AllFields(t).All(f => IsPlain(f.FieldType, judging));
        }
    }

    // What every game shares and no game's identity is in, and what the form sets itself.
    private static readonly Type[] PlainBases =
    [
        typeof(CardData.ICardRepository), typeof(CardData.IPrintedCardBuild), typeof(CardData.CardEntity), typeof(ValueObjects.ManaCost),
        typeof(Dungeons.DungeonDefinition), typeof(Definitions.IDefinitionData), typeof(MemberInfo), typeof(Module),
        typeof(Assembly), typeof(System.Text.RegularExpressions.Regex), typeof(System.Globalization.CultureInfo),
        typeof(ILogicalClock), typeof(IDeterministicIdSource),
    ];

    private static bool IsComparer(Type t) =>
        t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true && !t.IsInterface
        && t.GetInterfaces().Any(i => IsGeneric(i, typeof(IEqualityComparer<>)) || IsGeneric(i, typeof(IComparer<>)));

    private static bool IsWalkedSystemType(Type t) =>
        typeof(Delegate).IsAssignableFrom(t) || typeof(IEnumerable).IsAssignableFrom(t) || t.IsValueType
        || t.Name.StartsWith("Tuple`", StringComparison.Ordinal) || t.Name.StartsWith("Lazy`", StringComparison.Ordinal)
        || t.Name.StartsWith("LinkedListNode`", StringComparison.Ordinal)
        || IsGeneric(t, typeof(StrongBox<>));

    private static bool IsGeneric(Type t, Type definition) => t.IsGenericType && t.GetGenericTypeDefinition() == definition;

    private static IEnumerable<FieldInfo> AllFields(Type t)
    {
        for (var c = t; c is not null && c != typeof(object) && c != typeof(ValueType); c = c.BaseType)
            foreach (var f in c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                yield return f;
    }

    private static IEnumerable<FieldInfo> FieldsOf(Type t) => AllFields(t).Where(f => !IsPlain(f.FieldType)
        // What a card is called is settled for all of them together (Renumber).
        && !(f.DeclaringType == typeof(Card) && f.Name is "<InstanceId>k__BackingField" or "<Timestamp>k__BackingField"));

    private static bool IsImmutableCollection(Type t) =>
        t.IsGenericType && t.Namespace == "System.Collections.Immutable" && t.Name.StartsWith("Immutable", StringComparison.Ordinal);

    // Found or ordered by hashes or by comparisons of what it holds, or the runtime's own layout: walking its
    // fields would leave it looking for the old identities.
    private static bool IsUnsupportedCollection(Type t) =>
        t.IsArray || IsImmutableCollection(t)
        || t.Namespace is "System.Collections" or "System.Collections.Concurrent" or "System.Collections.Frozen"
        || t.Namespace?.StartsWith("System", StringComparison.Ordinal) == true
            && (t.Name.StartsWith("Sorted", StringComparison.Ordinal) || t.Name.StartsWith("Ordered", StringComparison.Ordinal)
                || t.Name.StartsWith("Lookup`", StringComparison.Ordinal));

    private static Exception Unsupported(Type t) =>
        new NotSupportedException($"A copy of a game cannot rename what {t} holds (#6031).");

    private abstract class Shape
    {
        private static readonly ConcurrentDictionary<Type, Shape?> Known = new();

        /// <summary>It may be the game's as well: replaced where it is held, never written. What it alone holds
        /// is shared with it.</summary>
        internal virtual bool Shared => false;

        /// <summary>It cannot be written where it lies: another takes its place. What it holds is the
        /// copy's own.</summary>
        internal virtual bool ReplacedOnly => false;

        /// <summary>A card, a player, a zone, a service or the game: the copy's own, checked to be so.</summary>
        internal virtual bool OfTheGame => false;

        /// <summary>The order it is read in says nothing: walked once everything else has been named.</summary>
        internal virtual bool Unordered => false;

        internal virtual bool HasValueEquality => false;

        internal abstract void Walk(object o, SeatCanonicalForm form);

        internal virtual object Rewritten(object o, SeatCanonicalForm form) => throw Unsupported(o.GetType());

        internal static Shape? Of(Type t) => Known.GetOrAdd(t, static type => Make(type));

        private static Shape? Make(Type t)
        {
            if (IsPlain(t)) return null;
            if (typeof(IPlayerAgent).IsAssignableFrom(t) || t == typeof(SimRebinder) || t == typeof(TriggerOccurrence)
                || IsGeneric(t, typeof(ConditionalWeakTable<,>)) || IsGeneric(t, typeof(WeakReference<>)) || t == typeof(WeakReference))
                throw Unsupported(t);
            if (t == typeof(GameRandom)) return new Source();
            if (t == typeof(Guid)) return new Boxed<Guid>();
            if (t == typeof(ObjectRef)) return new Boxed<ObjectRef>();
            if (t == typeof(Timestamp)) return new Boxed<Timestamp>();
            if (t == typeof(DateTime)) return new Boxed<DateTime>();
            if (t == typeof(DealtDeck)) return new Dealt();
            if (typeof(Delegate).IsAssignableFrom(t)) return new Closure();

            Type? shape = null;
            if (t.IsSZArray) shape = typeof(ArrayOf<>);
            else if (IsGeneric(t, typeof(List<>))) shape = typeof(ListOf<>);
            else if (IsGeneric(t, typeof(HashSet<>))) shape = typeof(SetOf<>);
            else if (IsGeneric(t, typeof(Dictionary<,>))) shape = typeof(MapOf<,>);
            else if (IsGeneric(t, typeof(ImmutableArray<>))) shape = typeof(BoxedArrayOf<>);
            else if (IsGeneric(t, typeof(ImmutableList<>))) shape = typeof(FixedListOf<>);
            else if (IsGeneric(t, typeof(ImmutableHashSet<>))) shape = typeof(FixedSetOf<>);
            else if (IsGeneric(t, typeof(ImmutableDictionary<,>))) shape = typeof(FixedMapOf<,>);
            if (shape is not null)
            {
                Type[] arguments = t.IsArray ? [t.GetElementType()!] : t.GetGenericArguments();
                return arguments.All(IsPlain) ? null : (Shape)Activator.CreateInstance(shape.MakeGenericType(arguments))!;
            }

            if (IsUnsupportedCollection(t)) throw Unsupported(t);
            return new Fields(t);
        }
    }

    private sealed class Fields : Shape
    {
        private static readonly Func<object, object> Copied = (Func<object, object>)typeof(object)
            .GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!.CreateDelegate(typeof(Func<object, object>));

        private readonly Action<object, SeatCanonicalForm> _walk;

        internal Fields(Type t)
        {
            OfTheGame = typeof(Card).IsAssignableFrom(t) || typeof(Player).IsAssignableFrom(t) || typeof(Game.Game).IsAssignableFrom(t)
                || SimRebinder.Classify(t) is SimRebinder.Kind.Zone or SimRebinder.Kind.Service;
            // What the copy path does not copy is shared here: one judge of it.
            Shared = !OfTheGame && SimRebinder.Classify(t) is SimRebinder.Kind.Leaf or SimRebinder.Kind.Unknown;
            // What a copy may be handed as it is, though the copy path would copy it: a boxed struct, a record,
            // which nothing writes, and the locals of a closure.
            _replacedOnly = !OfTheGame && (t.IsValueType || t.GetMethod("<Clone>$") is not null
                || t.IsDefined(typeof(CompilerGeneratedAttribute)));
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

        private readonly bool _replacedOnly;

        internal override bool Shared { get; }
        internal override bool ReplacedOnly => _replacedOnly;
        internal override bool OfTheGame { get; }
        internal override bool HasValueEquality { get; }

        internal override void Walk(object o, SeatCanonicalForm form) => _walk(o, form);

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var copy = Copied(o);
            // Before it is walked: a closure can reach itself.
            form._replaced[o] = copy;
            _walk(copy, form);
            return copy;
        }
    }

    // An id, an object or a moment held as an object.
    private sealed class Boxed<T> : Shape
        where T : struct
    {
        internal override bool ReplacedOnly => true;
        internal override bool HasValueEquality => true;

        internal override void Walk(object o, SeatCanonicalForm form)
        {
            var value = (T)o;
            Through(ref value, form);
        }

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var value = (T)o;
            Through(ref value, form);
            return value;
        }
    }

    private sealed class BoxedArrayOf<T> : Shape
    {
        internal override bool ReplacedOnly => true;

        internal override void Walk(object o, SeatCanonicalForm form)
        {
            var value = (ImmutableArray<T>)o;
            Elements(ref value, form);
        }

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var value = (ImmutableArray<T>)o;
            Elements(ref value, form);
            return value;
        }
    }

    private sealed class Source : Shape
    {
        internal override bool Shared => true;

        internal override void Walk(object o, SeatCanonicalForm form) => form._touched = true;

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            form._changed = true;
            return form.Random;
        }
    }

    private sealed class Dealt : Shape
    {
        internal override bool Shared => true;

        internal override void Walk(object o, SeatCanonicalForm form)
        {
            var deck = (DealtDeck)o;
            for (var i = 0; i < deck.Count; i++)
            {
                var id = deck[i].Id;
                form.Name(ref id);
            }
        }

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            form._changed = true;
            return ((DealtDeck)o).Renamed(form.Named);
        }
    }

    private sealed class Closure : Shape
    {
        // A delegate cannot change: another over the replaced target takes its place where it is held.
        internal override bool ReplacedOnly => true;

        internal override void Walk(object o, SeatCanonicalForm form)
        {
            var code = (Delegate)o;
            if (code.HasSingleTarget)
            {
                var target = code.Target;
                if (target is not null) Reference(ref target, form);
                return;
            }
            foreach (var part in code.GetInvocationList())
            {
                object? held = part;
                Reference(ref held, form);
            }
        }

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var code = (Delegate)o;
            if (code.HasSingleTarget)
            {
                if (code.Target is not { } target) return o;
                var held = target;
                Reference(ref held, form);
                if (ReferenceEquals(held, target)) return o;
                form._changed = true;
                return Carried(code, Delegate.CreateDelegate(o.GetType(), held, code.Method));
            }
            var parts = code.GetInvocationList();
            var changed = false;
            for (var i = 0; i < parts.Length; i++)
            {
                object part = parts[i];
                var held = part;
                Reference(ref held, form);
                if (ReferenceEquals(held, part)) continue;
                parts[i] = (Delegate)held;
                changed = true;
            }
            form._changed |= changed;
            return changed ? Carried(code, Delegate.Combine(parts)!) : o;
        }
    }

    // #4148 — what is kept of a delegate beside it, such as a mana ability's life cost, goes with the one that
    // takes its place. Nothing else that such a table is keyed by is replaced.
    private static Delegate Carried(Delegate from, Delegate to)
    {
        foreach (var carry in SimSideTables.For(from.GetType())) carry(from, to, null!);
        return to;
    }

    private sealed class ArrayOf<T> : Shape
    {
        // An array of values the game never writes again may be handed to a copy as it is.
        internal override bool ReplacedOnly => true;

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
            // Held by reference: what the items are is written where they lie.
            if (!set.Any(form.IsFoundByValue)) return;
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
                    Through(ref one, form);
                    Through(ref held, form);
                }
                return;
            }
            if (!map.Keys.Any(form.IsFoundByValue))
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
                    Through(ref held, form);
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
                Through(ref one, form);
                Through(ref held, form);
                copy.Add(one, held);
            }
            return copy;
        }
    }

    private sealed class FixedListOf<T> : Shape
    {
        internal override bool ReplacedOnly => true;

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
        internal override bool ReplacedOnly => true;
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
            var items = set.ToArray();
            foreach (ref var item in items.AsSpan()) Through(ref item, form);
            return ImmutableHashSet.Create(set.KeyComparer, items);
        }
    }

    private sealed class FixedMapOf<TKey, TValue> : Shape
        where TKey : notnull
    {
        internal override bool ReplacedOnly => true;
        internal override bool Unordered => true;

        internal override void Walk(object o, SeatCanonicalForm form)
        {
            foreach (var (key, value) in form.Ordered((ImmutableDictionary<TKey, TValue>)o, pair => pair.Key))
            {
                var (one, held) = (key, value);
                Through(ref one, form);
                Through(ref held, form);
            }
        }

        internal override object Rewritten(object o, SeatCanonicalForm form)
        {
            var map = (ImmutableDictionary<TKey, TValue>)o;
            var entries = map.ToArray();
            foreach (ref var entry in entries.AsSpan())
            {
                var (one, held) = (entry.Key, entry.Value);
                Through(ref one, form);
                Through(ref held, form);
                entry = new(one, held);
            }
            return ImmutableDictionary.CreateRange(map.KeyComparer, map.ValueComparer, entries);
        }
    }

    // A set or a map of the runtime's is read in the order of its keys' hashes, which is the order of the game's
    // ids. Its items are taken by the names already given; where two are told apart by nothing but their old ids,
    // there is no order that follows from the copy.
    private T[] Ordered<T, TKey>(IEnumerable<T> items, Func<T, TKey> key)
    {
        var named = items.Select(item => (Item: item, Name: NameSoFar(key(item)))).OrderBy(pair => pair.Name).ToArray();
        for (var i = 1; i < named.Length; i++)
            if (named[i].Name == named[i - 1].Name)
                throw new NotSupportedException($"Two {typeof(TKey)} keys are told apart by their ids alone (#6031).");
        return Array.ConvertAll(named, pair => pair.Item);
    }

    private (Guid Id, int Incarnation, string Text) NameSoFar(object? value) => value switch
    {
        ObjectRef one when _given.Contains(one.CardId) => (one.CardId, one.Incarnation, ""),
        ObjectRef one when _ids.TryGetValue(one.CardId, out var name) => (name, one.Incarnation, ""),
        Guid id when _given.Contains(id) => (id, 0, ""),
        Guid id when _ids.TryGetValue(id, out var name) => (name, 0, ""),
        Card card => NameSoFar(card.Ref),
        Player player => NameSoFar(player.Id),
        // Not named yet: told from the others by nothing the copy has.
        ObjectRef or Guid => default,
        { } plain when Shape.Of(plain.GetType()) is null => (default, 0, plain.ToString() ?? ""),
        _ => default,
    };
}

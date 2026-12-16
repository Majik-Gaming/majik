namespace Majik.Core.Events;

/// <summary>
/// Default in-process <see cref="IEventBus"/>.
///
/// Isolation contract: every handler is invoked inside a try/catch. A
/// throwing handler is reported via the optional
/// <see cref="OnHandlerError"/> sink and the loop continues. This is
/// deliberate — one bad subscriber must not abort delivery to the rest
/// of the engine (combat code, SBA, trigger manager) which depend on
/// observing the same event stream.
///
/// <para><strong>DEBUG fail-fast:</strong> <c>GameFacade</c> wires
/// <see cref="OnHandlerError"/> to a sink that <em>rethrows</em> in
/// DEBUG builds (via <c>GameFacadeErrorSinkInitializer</c>). This is
/// intentional: event-handler bodies must not throw on normal execution
/// paths — a throw in DEBUG means a real engine bug and the process
/// crash surfaces it immediately. Release builds leave the sink null so
/// handler exceptions are silently swallowed, preserving live-game
/// isolation. Consequence: if you add a new event handler that can throw
/// under ordinary conditions you will see an unhandled-exception crash in
/// tests/DEBUG before anything reaches production.</para>
/// </summary>
public class EventBus : IEventBus
{
    // A zone service and trigger manager constructed separately on the same bus
    // still share the before-event matching phase.
    internal Abilities.TriggerManager? ZoneTriggers { get; set; }

    /// <summary>The handlers that are the game's own wiring (its driver's, its
    /// bookkeeping's): a simulated copy wires its own, so none is carried
    /// (#5822). Shared with <see cref="Game.GameServices.Wiring"/>.</summary>
    internal HashSet<object> Wiring { get; init; } = new(ReferenceEqualityComparer.Instance);

    // #6099 - record the subscription slot, not the delegate. The same delegate can occur
    // outside a build, in two nested builds, or twice in one build. Publish never reads this.
    private Dictionary<(Type Event, bool Async), List<Cards.Card?>>? _origins;
    private List<(List<Cards.Card?> Owners, int Index)>? _made;
    private int _building;

    internal int BeginBuild()
    {
        _building++;
        return _made?.Count ?? 0;
    }

    // Inner builds finish first. A failed build leaves no pending slots for its caller to claim.
    internal void EndBuild(int mark, Cards.Card? card)
    {
        if (_made is { } made)
        {
            for (var i = mark; i < made.Count; i++)
                if (made[i].Index >= 0) made[i].Owners[made[i].Index] = card;
            made.RemoveRange(mark, made.Count - mark);
        }
        if (--_building == 0) _made = null;
    }

    private void Record(Type type, bool async, int index, Cards.Card? card)
    {
        if (card is null && _building == 0) return;
        var owners = Owners(type, async, index + 1);
        while (owners.Count < index) owners.Add(null);
        owners.Add(card);
        if (card is null) (_made ??= []).Add((owners, index));
    }

    private List<Cards.Card?> Owners(Type type, bool async, int capacity)
    {
        _origins ??= new();
        if (!_origins.TryGetValue((type, async), out var owners))
            _origins[(type, async)] = owners = new(capacity);
        return owners;
    }

    private void Forget(Type type, bool async, int index)
    {
        if (_origins is null || !_origins.TryGetValue((type, async), out var owners) || index >= owners.Count) return;
        owners.RemoveAt(index);
        if (owners.Count == 0) _origins.Remove((type, async));
        // Keep build marks stable even if an inner build removes an outer subscription.
        if (_made is null) return;
        for (var i = 0; i < _made.Count; i++)
        {
            var slot = _made[i];
            if (slot.Owners == owners && slot.Index >= index)
                _made[i] = (owners, slot.Index == index ? -1 : slot.Index - 1);
        }
    }

    /// <summary>The first subscription of this delegate. Use HandlersMadeFor for repeated delegates.</summary>
    internal Cards.Card? MadeFor(Delegate handler) =>
        HandlersMadeFor().FirstOrDefault(h => ReferenceEquals(h.Handler, handler)).Card;

    internal IReadOnlyList<(Type Event, Delegate Handler, Cards.Card? Card)> HandlersMadeFor()
    {
        var result = new List<(Type, Delegate, Cards.Card?)>();
        AddChannel(_syncHandlers, false);
        AddChannel(_asyncHandlers, true);
        return result;

        void AddChannel(Dictionary<Type, IReadOnlyList<Delegate>> channel, bool async)
        {
            foreach (var (type, handlers) in channel)
            {
                var owners = _origins?.GetValueOrDefault((type, async));
                for (var i = 0; i < handlers.Count; i++)
                    result.Add((type, handlers[i], owners is not null && i < owners.Count ? owners[i] : null));
            }
        }
    }

    internal bool IsRecordingABuild => _building > 0;
    internal int OriginCount => _origins?.Values.Sum(list => list.Count(card => card is not null)) ?? 0;

    // Copy-on-write handler stores. Each value/field below holds an
    // IMMUTABLE list reference. Subscribe/Unsubscribe replace the reference
    // with a fresh list (never mutate in place); Publish/PublishAsync read
    // the current reference and iterate it directly with NO per-publish copy.
    //
    // Re-entrancy: an in-flight Publish has already captured the list
    // reference for the channel it is iterating, so a Subscribe/Unsubscribe
    // performed by a handler swaps the field to a NEW list and leaves the
    // captured snapshot untouched. This reproduces exactly the old
    // `.ToArray()` semantics — a handler subscribed or removed mid-dispatch
    // is NOT observed by the in-flight loop — without allocating on the hot
    // publish path.
    private Dictionary<Type, IReadOnlyList<Delegate>> _syncHandlers = new();
    private Dictionary<Type, IReadOnlyList<Delegate>> _asyncHandlers = new();
    private IReadOnlyList<Action<GameEvent>> _globalSyncHandlers = Array.Empty<Action<GameEvent>>();
    // Observers (the client bridge) run FIRST, before every other handler of
    // the event, so an event a handler publishes while this one is delivered
    // (a trigger triggering on a move) reaches them after this one: they see
    // events in publication order. See IEventBus.SubscribeObserver.
    private IReadOnlyList<Action<GameEvent>> _observers = Array.Empty<Action<GameEvent>>();

    /// <summary>Subscribed handlers of every kind (the card-build double-registration
    /// guard compares counts, #3654 stage 1).</summary>
    public int HandlerCount =>
        _syncHandlers.Values.Sum(l => l.Count) + _asyncHandlers.Values.Sum(l => l.Count)
        + _globalSyncHandlers.Count + _observers.Count;

    /// <summary>Every handler subscribed to one kind of event, sync and async.</summary>
    internal IReadOnlyList<(Type Event, Delegate Handler)> TypedHandlers() =>
        _syncHandlers.Concat(_asyncHandlers)
            .SelectMany(p => p.Value.Select(h => (p.Key, h)))
            .ToList();

    /// <summary>Subscribe a handler whose event type is known only at run time (one taken from <see cref="TypedHandlers"/>, or made from it).</summary>
    /// <param name="madeFor">The card the handler is subscribed for, when it is a card's (#6099): a permanent
    /// that is a copy of another card (CR 707.2).</param>
    internal void SubscribeTyped(Type eventType, Delegate handler, Cards.Card? madeFor = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (handler.Method.ReturnType == typeof(Task)) Add(ref _asyncHandlers, eventType, handler, madeFor);
        else Add(ref _syncHandlers, eventType, handler, madeFor);
    }

    /// <summary>Undo <see cref="SubscribeTyped"/>.</summary>
    internal void UnsubscribeTyped(Type eventType, Delegate handler)
    {
        if (handler.Method.ReturnType == typeof(Task)) Remove(ref _asyncHandlers, eventType, handler);
        else Remove(ref _syncHandlers, eventType, handler);
    }

    /// <summary>
    /// #5822 — the handlers cards and rules subscribed are in force in a
    /// simulated copy too: each is bound to the copy and subscribed on
    /// <paramref name="copy"/> in the same order. Left out are
    /// <paramref name="wiring"/>, observers, and every handler whose code is not
    /// the engine's: a host's, a bot's or a test's watcher watches one game.
    /// </summary>
    internal void CarryInto(EventBus copy, Simulation.SimRebinder rebinder, IReadOnlySet<object> wiring, Simulation.SeatFork? seat = null)
    {
        copy._syncHandlers = Carried(_syncHandlers, copy._syncHandlers, copy, rebinder, wiring, false, seat);
        copy._asyncHandlers = Carried(_asyncHandlers, copy._asyncHandlers, copy, rebinder, wiring, true, seat);
    }

    private Dictionary<Type, IReadOnlyList<Delegate>> Carried(
        Dictionary<Type, IReadOnlyList<Delegate>> source, Dictionary<Type, IReadOnlyList<Delegate>> target,
        EventBus copy, Simulation.SimRebinder rebinder, IReadOnlySet<object> wiring, bool async, Simulation.SeatFork? seat)
    {
        Dictionary<Type, IReadOnlyList<Delegate>>? next = null;
        // CR 400.2 — which kind of event was listened for first can be a hidden card's doing.
        if (seat is not null) source = new(source.OrderBy(entry => entry.Key.FullName, StringComparer.Ordinal));
        foreach (var (type, handlers) in source)
        {
            var owners = _origins?.GetValueOrDefault((type, async));
            List<Cards.Card?>? copiedOwners = null;
            List<Delegate>? list = null;
            var order = seat is null ? null : InOrder(seat, handlers.Count, owners);
            for (var at = 0; at < handlers.Count; at++)
            {
                var i = order?[at] ?? at;
                var handler = handlers[i];
                if (wiring.Contains(handler) || handler.Method.Module.Assembly != typeof(EventBus).Assembly) continue;
                var owner = OwnerAt(owners, i);
                if (seat?.Conceals(owner) == true) continue;
                if (list is null)
                {
                    target.TryGetValue(type, out var have);
                    // The number of skipped handlers can identify a concealed card (CR 400.2).
                    list = new List<Delegate>((have?.Count ?? 0) + (seat is null ? handlers.Count : 1));
                    if (have is not null) list.AddRange(have);
                }
                list.Add((Delegate)rebinder.Rebind(handler)!);
                // #6099 — the copy's handler is the copy's card's, as the source's is its card's.
                if (owner is { } card)
                {
                    copiedOwners ??= copy.Owners(type, async, list.Capacity);
                    while (copiedOwners.Count < list.Count - 1) copiedOwners.Add(null);
                    copiedOwners.Add(rebinder.RebindCard(card));
                }
            }
            if (list is not null) (next ??= new(target))[type] = list;
        }
        return next ?? target;
    }

    private static Cards.Card? OwnerAt(List<Cards.Card?>? owners, int i) => owners is not null && i < owners.Count ? owners[i] : null;

    private static int[] InOrder(Simulation.SeatFork seat, int count, List<Cards.Card?>? owners) =>
        [.. seat.InOrder(Enumerable.Range(0, count), i => OwnerAt(owners, i))];

    public void SubscribeObserver(Action<GameEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _observers = Append(_observers, handler);
    }

    public void UnsubscribeObserver(Action<GameEvent> handler)
    {
        if (handler == null) return;
        _observers = RemoveFrom(_observers, handler);
    }

    private void NotifyObservers(GameEvent @event)
    {
        var observers = _observers;
        for (var i = 0; i < observers.Count; i++)
        {
            var o = observers[i];
            SafeInvoke(() => o(@event), @event);
        }
    }

    /// <summary>
    /// Optional sink invoked when a handler throws. Receives the
    /// exception and the event being published. Set to null to swallow
    /// silently (default). The bus never propagates handler exceptions
    /// to the publisher.
    ///
    /// <para><strong>DEBUG fail-fast:</strong> <c>GameFacade</c> sets this
    /// to a rethrowing sink in DEBUG builds so any handler exception
    /// crashes the process immediately — surfacing real engine bugs during
    /// development and in the test suite. Handler bodies must therefore not
    /// throw on normal execution paths. See <c>GameFacadeErrorSinkInitializer</c>
    /// and the class-level summary for details.</para>
    /// </summary>
    public Action<Exception, GameEvent>? OnHandlerError { get; set; }

    public void Subscribe<T>(Action<T> handler) where T : GameEvent
    {
        ArgumentNullException.ThrowIfNull(handler);
        Add(ref _syncHandlers, typeof(T), handler);
    }

    /// <summary>Subscribe a handler that is part of a game's own wiring
    /// (<see cref="Wiring"/>).</summary>
    internal void SubscribeWiring<T>(Action<T> handler) where T : GameEvent
    {
        Wiring.Add(handler);
        Subscribe(handler);
    }

    public void Subscribe<T>(Func<T, Task> handler) where T : GameEvent
    {
        ArgumentNullException.ThrowIfNull(handler);
        Add(ref _asyncHandlers, typeof(T), handler);
    }

    public void Unsubscribe<T>(Action<T> handler) where T : GameEvent
    {
        Remove(ref _syncHandlers, typeof(T), handler);
    }

    public void Unsubscribe<T>(Func<T, Task> handler) where T : GameEvent
    {
        Remove(ref _asyncHandlers, typeof(T), handler);
    }

    public void Publish<T>(T @event) where T : GameEvent
    {
        ArgumentNullException.ThrowIfNull(@event);
        NotifyObservers(@event);

        var type = typeof(T);
        // Capture each channel's live reference once. COW guarantees the
        // captured list is never mutated by a re-entrant subscribe/unsubscribe
        // (those swap the field), so iterating directly is re-entrancy-safe
        // and matches the old `.ToArray()` snapshot semantics with zero copy.
        if (_syncHandlers.TryGetValue(type, out var sync))
        {
            for (var i = 0; i < sync.Count; i++)
            {
                if (sync[i] is Action<T> typed)
                    SafeInvoke(() => typed(@event), @event);
            }
        }

        if (_asyncHandlers.TryGetValue(type, out var asyncHandlers))
        {
            for (var i = 0; i < asyncHandlers.Count; i++)
            {
                if (asyncHandlers[i] is Func<T, Task> typed)
                    SafeFireAndForget(() => typed(@event), @event);
            }
        }

        var globalSync = _globalSyncHandlers;
        for (var i = 0; i < globalSync.Count; i++)
        {
            var g = globalSync[i];
            SafeInvoke(() => g(@event), @event);
        }
    }

    public async Task PublishAsync<T>(T @event) where T : GameEvent
    {
        ArgumentNullException.ThrowIfNull(@event);
        NotifyObservers(@event);

        var type = typeof(T);
        if (_syncHandlers.TryGetValue(type, out var sync))
        {
            for (var i = 0; i < sync.Count; i++)
            {
                if (sync[i] is Action<T> typed)
                    SafeInvoke(() => typed(@event), @event);
            }
        }

        if (_asyncHandlers.TryGetValue(type, out var asyncHandlers))
        {
            for (var i = 0; i < asyncHandlers.Count; i++)
            {
                if (asyncHandlers[i] is Func<T, Task> typed)
                    await SafeAwait(() => typed(@event), @event).ConfigureAwait(false);
            }
        }

        var globalSync = _globalSyncHandlers;
        for (var i = 0; i < globalSync.Count; i++)
        {
            var g = globalSync[i];
            SafeInvoke(() => g(@event), @event);
        }
    }

    public void SubscribeAll(Action<GameEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _globalSyncHandlers = Append(_globalSyncHandlers, handler);
    }

    public void UnsubscribeAll(Action<GameEvent> handler)
    {
        if (handler == null) return;
        _globalSyncHandlers = RemoveFrom(_globalSyncHandlers, handler);
    }

    // --- Copy-on-write store mutators ---------------------------------
    // Each swaps a fresh list/dictionary reference into the field. Never
    // mutates a list an in-flight Publish may be iterating.

    private void Add(ref Dictionary<Type, IReadOnlyList<Delegate>> map, Type t, Delegate d, Cards.Card? madeFor = null)
    {
        var next = new Dictionary<Type, IReadOnlyList<Delegate>>(map);
        if (next.TryGetValue(t, out var existing))
        {
            var list = new List<Delegate>(existing.Count + 1);
            list.AddRange(existing);
            list.Add(d);
            next[t] = list;
        }
        else
        {
            next[t] = new List<Delegate> { d };
        }
        Record(t, ReferenceEquals(map, _asyncHandlers), existing?.Count ?? 0, madeFor);
        map = next;
    }

    private void Remove(ref Dictionary<Type, IReadOnlyList<Delegate>> map, Type t, Delegate d)
    {
        if (!map.TryGetValue(t, out var existing)) return;
        var idx = IndexOf(existing, d);
        if (idx < 0) return;
        Forget(t, ReferenceEquals(map, _asyncHandlers), idx);

        var next = new Dictionary<Type, IReadOnlyList<Delegate>>(map);
        if (existing.Count == 1)
        {
            next.Remove(t);
        }
        else
        {
            var list = new List<Delegate>(existing.Count - 1);
            for (var i = 0; i < existing.Count; i++)
            {
                if (i != idx) list.Add(existing[i]);
            }
            next[t] = list;
        }
        map = next;
    }

    private static IReadOnlyList<TDelegate> Append<TDelegate>(IReadOnlyList<TDelegate> source, TDelegate d)
    {
        var list = new List<TDelegate>(source.Count + 1);
        list.AddRange(source);
        list.Add(d);
        return list;
    }

    private static IReadOnlyList<TDelegate> RemoveFrom<TDelegate>(IReadOnlyList<TDelegate> source, TDelegate d)
    {
        var idx = -1;
        for (var i = 0; i < source.Count; i++)
        {
            if (Equals(source[i], d)) { idx = i; break; }
        }
        if (idx < 0) return source;

        var list = new List<TDelegate>(source.Count - 1);
        for (var i = 0; i < source.Count; i++)
        {
            if (i != idx) list.Add(source[i]);
        }
        return list;
    }

    private static int IndexOf(IReadOnlyList<Delegate> source, Delegate d)
    {
        for (var i = 0; i < source.Count; i++)
        {
            if (Equals(source[i], d)) return i;
        }
        return -1;
    }

    private void SafeInvoke(Action body, GameEvent @event)
    {
        try { body(); }
        catch (Exception ex) when (ex is not UnsupportedGameActionException) { OnHandlerError?.Invoke(ex, @event); }
    }

    private async Task SafeAwait(Func<Task> body, GameEvent @event)
    {
        try { await body().ConfigureAwait(false); }
        catch (Exception ex) when (ex is not UnsupportedGameActionException) { OnHandlerError?.Invoke(ex, @event); }
    }

    private void SafeFireAndForget(Func<Task> body, GameEvent @event)
    {
        // From the sync publish path we cannot await. Catch synchronous
        // throws from the handler invocation itself; observe the returned
        // task so async exceptions still reach OnHandlerError. Handlers
        // run out-of-band; callers needing ordered completion must use
        // PublishAsync instead.
        Task task;
        try { task = body(); }
        catch (Exception ex) { OnHandlerError?.Invoke(ex, @event); return; }

        if (task == null) return;
        _ = task.ContinueWith(
            t =>
            {
                if (t.Exception is { } agg)
                {
                    foreach (var inner in agg.InnerExceptions)
                        OnHandlerError?.Invoke(inner, @event);
                }
            },
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
    }
}

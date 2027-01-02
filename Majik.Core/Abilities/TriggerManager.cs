using System.Collections.Immutable;
using Majik.Core.Decisions;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.Abilities;

/// <summary>
/// Service for managing triggered abilities (Rule 603).
///
/// Responsibilities:
///   - Track which triggered abilities are currently "active" (their source is in
///     one of the ability's ActiveZones).
///   - Listen to every game event and queue any ability whose condition matches.
///   - Drain the pending queue onto the stack in APNAP order the next time a
///     player would receive priority (Rule 603.3).
///
/// Two registration paths:
///   - <see cref="RegisterTriggeredAbility"/> / <see cref="UnregisterTriggeredAbility"/>:
///     explicit, for callers that manage lifecycle themselves (e.g. delayed triggers).
///   - <see cref="BindCard"/>: zone-driven; the manager subscribes to
///     <see cref="CardMovedEvent"/> and registers/unregisters the card's triggered
///     abilities as it moves into/out of their ActiveZones (Rule 603.6a).
/// </summary>
public partial class TriggerManager
{
    private readonly HashSet<ITriggeredAbility> _abilities = new();
    private List<TriggeredAbility>? _combatForecastTriggers;
    private int _watchedCombatCount;
    private int _declarationForecastCount;
    private int _blockChangeListeners;
    private int _blockSizeListeners;
    private int _delayedCombatForecastCount;
    private int _hostTapListeners;

    internal bool HasBlockChangeListeners => _blockChangeListeners != 0;
    internal bool HasBlockSizeListeners => _blockSizeListeners != 0;
    internal bool HasDelayedCombatForecast => _delayedCombatForecastCount != 0;

    /// <summary>Whether an Aura or Equipment in this game watches its host become tapped (CR 603.2e).</summary>
    internal bool HasHostTapListeners => _hostTapListeners != 0;

    internal bool HasWatchedCombatForecast => _watchedCombatCount != 0;
    internal bool HasDeclarationForecast => _declarationForecastCount != 0;

    // The bot reads only battlefield registrations. Copies, grants, and zone changes use
    // the normal registration lifecycle (CR 603.2, 603.6, 707.2).
    public IReadOnlyList<TriggeredAbility> CombatForecastTriggers =>
        (IReadOnlyList<TriggeredAbility>?)_combatForecastTriggers ?? Array.Empty<TriggeredAbility>();

    private static bool ForCombatForecast(TriggeredAbility ability) =>
        ability.KeywordName == Myriad.Keyword
        || ability.Definition is { FunctionsIn: ZoneType.Battlefield } frame
        && (frame.Targets.Count == 0 || frame.HasLiveAttackReturn || CombatHitValue.IncludesOptional(frame))
        && (!frame.Optional && ability.OptionalPrompt is null
            || frame.CombatForecast?.IncludesOptional(frame.Effect) == true
            || CombatHitValue.IncludesOptional(frame))
        && (frame.CombatForecast is not null || WatchesCombat(ability.Condition.EventType) || ForecastsCombatEnd(frame));

    private static bool ForecastsCombatEnd(TriggeredAbilityDef? frame) => frame?.Effect is EffectDef.DelayedObjectAction
        { Timing: TokenFateTiming.EndOfCombat };

    // As every published event is matched: "enters or attacks" and "attacks or blocks" watch a base type (CR 603.2).
    private static bool WatchesCombat(Type watched) =>
        watched.IsAssignableFrom(typeof(CreatureAttacksEvent)) || watched.IsAssignableFrom(typeof(AttackersDeclaredEvent))
        || watched.IsAssignableFrom(typeof(CombatDamageDealtEvent)) || watched.IsAssignableFrom(typeof(CreaturesHitPlayer));

    /// <summary>Read the ordinary combat condition without publishing a firing (CR 603.2).</summary>
    public (Player? Player, int? Amount)? PreviewCombatTrigger(TriggeredAbility ability, GameEvent occurrence)
    {
        if (!ability.Condition.EventType.IsInstanceOfType(occurrence) || !ForCombatForecast(ability)) return null;
        return Match(ability, occurrence, null) is { } match ? (match.Values.Player, match.Values.Amount) : null;
    }
    private readonly HashSet<ITriggeredAbility> _lookBack = new();
    private ITriggeredAbility[]? _lookBackSnapshot;
    private int _watchedDepartures;
    private int _damageDepartures;

    /// <summary>Registered triggered abilities (the card-build double-registration
    /// guard compares counts, #3654 stage 1).</summary>
    public int RegisteredCount => _abilities.Count;
    private readonly List<ITriggeredAbility> _pending = new();
    // Taken off _pending to be put on the stack, and not all there yet.
    private readonly List<ITriggeredAbility> _announcing = new();
    private Announcements? _announcement;
    private readonly HashSet<ICard> _boundCards = new();

    // Cached snapshot of _abilities for the evaluation loops. Rebuilt lazily
    // when _abilitiesDirty is set by any mutator of _abilities. The loops
    // capture this array BEFORE iterating, so a registration/unregistration
    // performed mid-loop marks the snapshot dirty for the NEXT event but does
    // not affect the in-flight loop — exactly reproducing the old
    // `_abilities.ToList()` snapshot-per-call semantics with zero allocation
    // on the steady-state hot path (snapshot reused while membership is
    // stable).
    private TappedForManaAbility[] _tappedMana = [];
    private ManaAddedAbility[] _addedMana = [];

    internal Func<ManaFiring, ValueObjects.ManaCost>? ChooseManaForSynchronousEffect { get; set; }
    private ITriggeredAbility[] _abilitiesSnapshot = Array.Empty<ITriggeredAbility>();
    private bool _abilitiesDirty = true;
    private readonly Majik.Core.Stack.Stack _stack;
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Number of active Torpor Orb-like effects suppressing creature ETB triggers.
    /// CR 603.3 — when &gt; 0, triggered abilities whose trigger event is a
    /// creature entering the battlefield are not added to the pending queue.
    /// See <see cref="Effects.TorporOrbStaticEffect"/>.
    /// </summary>
    public int CreatureEtbTriggerSuppressionCount { get; set; }

    private Dictionary<ICard, (int Count, bool Present)>? _creatureEntrySuppressors;

    internal void RegisterCreatureEntrySuppressor(ICard source)
    {
        var sources = _creatureEntrySuppressors ??= new(ReferenceEqualityComparer.Instance);
        var present = source.IsPresentOnBattlefield;
        sources[source] = (sources.GetValueOrDefault(source).Count + 1, present);
        if (present) CreatureEtbTriggerSuppressionCount++;
    }

    internal void UnregisterCreatureEntrySuppressor(ICard source)
    {
        if (_creatureEntrySuppressors is not { } sources || !sources.TryGetValue(source, out var registered)) return;
        if (registered.Count == 1) sources.Remove(source);
        else sources[source] = (registered.Count - 1, registered.Present);
        if (registered.Present) CreatureEtbTriggerSuppressionCount--;
    }

    // CR 702.26b. Keep the physical registration and update the count at the status transition.
    internal void CreatureEntrySuppressorPhased(ICard source, bool present)
    {
        if (_creatureEntrySuppressors is not { } sources || !sources.TryGetValue(source, out var registered)
            || registered.Present == present) return;
        sources[source] = (registered.Count, present);
        CreatureEtbTriggerSuppressionCount += present ? registered.Count : -registered.Count;
    }

    private readonly List<(object Token, Func<ITriggeredAbility, bool> Suppressed)> _sourceSuppressions = new();

    /// <summary>
    /// CR 305.7 / 113.10 — suppress the triggered abilities of every source
    /// <paramref name="suppressed"/> matches (a land that has lost the
    /// abilities from its rules text under Blood Moon). Checked when an
    /// ability would trigger. Remove with <see cref="RemoveSourceSuppression"/>.
    /// </summary>
    public void AddSourceSuppression(object token, Func<object?, bool> suppressed)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(suppressed);
        AddAbilitySuppression(token, a => suppressed(a.Source));
    }

    internal void AddAbilitySuppression(object token, Func<ITriggeredAbility, bool> suppressed) =>
        _sourceSuppressions.Add((token, suppressed));

    public void RemoveSourceSuppression(object token) =>
        _sourceSuppressions.RemoveAll(e => ReferenceEquals(e.Token, token));

    /// <summary>Source suppressions in force (guard tests).</summary>
    internal int SourceSuppressionCount => _sourceSuppressions.Count;

    private bool SourceIsSuppressed(ITriggeredAbility ability)
    {
        foreach (var (_, suppressed) in _sourceSuppressions)
            if (suppressed(ability)) return true;
        return false;
    }

    public TriggerManager(Majik.Core.Stack.Stack stack, IEventBus? eventBus = null)
    {
        _stack = stack ?? throw new ArgumentNullException(nameof(stack));
        _eventBus = eventBus;
        if (eventBus is EventBus bus) bus.ZoneTriggers = this;

        _eventBus?.SubscribeAll(OnAnyEvent);
    }

    public int PendingCount => _pending.Count;

    internal bool WaitingNamesStackObject() =>
        _pending.Exists(static ability => ability is TriggeredAbility trigger && trigger.NamesStackObject);

    /// <summary>The abilities registered now, in the order they are matched.</summary>
    internal IReadOnlyCollection<ITriggeredAbility> Registered => _abilities;

    /// <summary>
    /// #5823 — the triggered abilities in force here are in force in
    /// <paramref name="copy"/>, the manager of a simulated copy of the game
    /// (CR 603.2, 603.6): the same registrations in the same order, each bound
    /// to the copy, with the source suppressions and the suppression count.
    /// Typed delayed registrations are rebuilt for the copy's objects (CR 603.7); what has
    /// already triggered is carried separately. Neither carries what the copy is wired with itself
    /// (<paramref name="wiring"/>).
    /// </summary>
    internal void CarryInto(TriggerManager copy, SimRebinder rebinder,
        IReadOnlyDictionary<Guid, ICard> cards, HashSet<object> wiring, TriggerBinder binder)
    {
        copy.CreatureEtbTriggerSuppressionCount = CreatureEtbTriggerSuppressionCount;
        if (_creatureEntrySuppressors is { Count: > 0 } entrySources)
        {
            copy._creatureEntrySuppressors = new(entrySources.Count, ReferenceEqualityComparer.Instance);
            foreach (var (source, registered) in entrySources)
                if (cards.TryGetValue(source.InstanceId, out var mapped)) copy._creatureEntrySuppressors.Add(mapped, registered);
                else if (registered.Present) copy.CreatureEtbTriggerSuppressionCount -= registered.Count;
        }
        foreach (var (token, suppressed) in _sourceSuppressions)
            copy._sourceSuppressions.Add((rebinder.Rebind(token)!,
                (Func<ITriggeredAbility, bool>)rebinder.Rebind(suppressed)!));

        if (_boundCards.Count > 0)
        {
            copy._boundCards.EnsureCapacity(_boundCards.Count);
            // Not BindCard: reading a library card's abilities binds it now, and most are never
            // needed (Card.RebindBehaviourWhenNeeded). What is registered for it is carried below.
            foreach (var card in _boundCards)
                if (cards.TryGetValue(card.InstanceId, out var mine)) copy._boundCards.Add(mine);
        }

        ImmutableArray<TriggerOccurrenceIssue> delayedBefore = CopyIssues.IsEmpty ? []
            : [.. CopyIssues.Where(issue => issue.Location == TriggerOccurrenceLocation.DelayedRegistration)];
        var delayedLog = new IssueLog<TriggerOccurrenceIssue>(delayedBefore, static issue => issue.SourceOrdinal);
        foreach (var ability in _abilities)
        {
            if (wiring.Contains(ability) || ability is TriggeredManaAbility { ExpiresAtCleanup: true }) continue;
            if (ability is DelayedTriggeredAbility delayed)
            {
                delayedLog.Reach();
                if (binder.BindDelayedRegistration(delayed) is { } restored) copy.AddAbility(restored);
                else
                {
                    var reason = delayed.Program is TriggerProgram.DelayedProgram && delayed.CarriesOnlyItsProgram
                        ? StackCopyReason.UnmappedOperand : StackCopyReason.UnsupportedTrigger;
                    delayedLog.Add(new(TriggerOccurrenceLocation.DelayedRegistration, delayedLog.Ordinal, delayed.Id, null, reason));
                }
                delayedLog.Next();
                continue;
            }
            var registered = (ITriggeredAbility)rebinder.Rebind(ability)!;
            copy.AddAbility(registered);
            // #6048 — a firing a program restores is a shell of its own, linked to this registration, so
            // the registration is the ability ready to trigger, with nothing of a firing left on it.
            if (ability is TriggeredAbility original && registered is TriggeredAbility standing
                && TriggerProgram.Select(original, TriggerSite.Waiting) == TriggerCarry.Build)
                standing.ClearOccurrenceState();
        }
        copy.CopyIssues = delayedLog.Finish();

        // CR 603.3 — a first firing the copy carries as the registered object itself is that object.
        // One that has triggered and is not carried that way leaves no stamp of its source on the
        // copy's ability for a later firing to take.
        foreach (var waiting in _pending)
            if (waiting is TriggeredAbility firing && !CarriedAsRegistered(firing) && _abilities.Contains(firing))
                ((TriggeredAbility)rebinder.Rebind(firing)!).ForgetQueuedFirings();
        foreach (var waiting in _announcing)
            if (waiting is TriggeredAbility firing && _abilities.Contains(firing))
                ((TriggeredAbility)rebinder.Rebind(firing)!).ForgetQueuedFirings();
    }

    // CR 113.7a, 603.3 — a queued firing is independent of the grant that produced it.
    private static bool CarriedAsRegistered(TriggeredAbility firing) =>
        TriggerProgram.Select(firing, TriggerSite.Waiting) == TriggerCarry.Rebind;

    /// <summary>
    /// What a copy of the game was not given of the triggered abilities that were not on a stack
    /// (#6048): registered as delayed, waiting, being put on the stack, or resolving, with the reason it was left out.
    /// Includes what the game this one was copied from had already lost (CR 603.3, 603.3b, 608.2).
    /// </summary>
    internal ImmutableArray<TriggerOccurrenceIssue> CopyIssues { get; private set; } = [];

    // The registrations of the waiting firings a copy was not given, until its resumed step has had them again.
    private ImmutableArray<Guid> _leftOut = [];
    private (GameEvent Occurrence, HashSet<Guid> Registrations)? _only;

    internal ImmutableArray<Guid> TakeLeftOut()
    {
        var taken = _leftOut;
        _leftOut = [];
        return taken;
    }

    /// <summary>Match <paramref name="occurrence"/> for the registrations named and no other, without announcing
    /// it: what a copy of the game could not carry of that occurrence's triggers (CR 603.2).</summary>
    internal void TriggerOnly(GameEvent occurrence, HashSet<Guid> registrations)
    {
        _only = (occurrence, registrations);
        try { EvaluateTriggers(occurrence); }
        finally { _only = null; }
    }

    /// <summary>
    /// Carry supported firings in their original order, without firing again (CR 603.3). A firing a
    /// program builds is bound by <paramref name="binder"/>, whose copy of its source, seats and operands it
    /// needs. One that cannot be carried, and the operations of <paramref name="source"/> that a copy
    /// cannot resume, are reported in <see cref="CopyIssues"/>, never left out silently (CR 603.3b, 608.2).
    /// </summary>
    internal void CarryWaitingTriggersFrom(TriggerManager source, TriggerBinder binder, ForkEntryIndex? entries)
    {
        var inherited = source.CopyIssues;
        _leftOut = [.. _leftOut, .. source._leftOut]; // an array of this copy's own
        // The usual fork has nothing waiting or open: nothing is allocated for it.
        if (source._pending.Count == 0 && source._announcing.Count == 0 && inherited.IsEmpty) return;

        ImmutableArray<TriggerOccurrenceIssue> waitingBefore = [], openBefore = [];
        if (!inherited.IsEmpty)
        {
            waitingBefore = [.. inherited.Where(issue => issue.Location == TriggerOccurrenceLocation.Waiting)];
            openBefore = [.. inherited.Where(issue => issue.Location is TriggerOccurrenceLocation.Announcing or TriggerOccurrenceLocation.Resolving)];
        }

        // Rebind the firing itself, even if its source has lost the ability.
        var log = new IssueLog<TriggerOccurrenceIssue>(waitingBefore, static issue => issue.SourceOrdinal);
        foreach (var waiting in source._pending)
        {
            log.Reach();
            TriggeredAbility? carried = null;
            var reasons = StackCopyReason.None;
            if (waiting is not TriggeredAbility firing) reasons = StackCopyReason.UnsupportedType;
            else
                switch (TriggerProgram.Select(firing, TriggerSite.Waiting))
                {
                    case TriggerCarry.Rebind:
                        // A copy of the game holds no live player or card (CR 113.7a).
                        carried = binder.Rebind(firing);
                        if (carried is null) reasons = StackCopyReason.UnmappedOperand;
                        break;
                    case TriggerCarry.Build:
                        carried = binder.Bind(firing, entryId: null);
                        if (carried is not null && firing.NamesStackObject)
                        {
                            if (firing.Firing.CastSpell is not null && !firing.ReadsCastSpellPower) entries ??= new(0);
                            if (!binder.BindStackOperands(firing, carried, entries)) carried = null;
                        }
                        if (carried is null) reasons = StackCopyReason.UnmappedOperand;
                        break;
                    default:
                        reasons = StackCopyReason.UnsupportedTrigger;
                        break;
                }
            if (carried is not null) _pending.Add(carried);
            else
            {
                log.Add(new(TriggerOccurrenceLocation.Waiting, log.Ordinal, waiting.Id, null, reasons));
                _leftOut = _leftOut.Add((waiting as TriggeredAbility)?.RegisteredOriginal.Id ?? waiting.Id);
            }
            log.Next();
        }
        CopyIssues = CopyIssues.AddRange(log.Finish());
        if (source._announcement is null && openBefore.IsEmpty) return;
        var issues = CopyIssues.ToBuilder();
        issues.AddRange(openBefore);
        // CR 603.3b — one report per interrupted operation, even if the same object occurs twice.
        for (var batch = source._announcement; batch is not null; batch = batch.Previous)
            if (batch.Next < batch.End)
                issues.Add(new(TriggerOccurrenceLocation.Announcing, batch.Next - batch.Start,
                    source._announcing[batch.Next].Id, null, StackCopyReason.SuspendedOperation));
        CopyIssues = issues.ToImmutable();
    }

    // CR 608.2 — a popped firing is outside the entries selected by the caller. A detached
    // stack can also have an active resolver, even when there is no seated trigger manager.
    internal void ReportResolution(Majik.Core.Stack.Stack? stack)
    {
        if (stack?.CurrentlyResolving is ITriggeredAbility firing)
            CopyIssues = CopyIssues.Add(new(TriggerOccurrenceLocation.Resolving, stack.Count, firing.Id,
                stack.CurrentlyResolvingEntryId, StackCopyReason.SuspendedOperation));
    }

    // CR 704.5v, 715.4. Pending firings count before they are placed on the stack.
    internal bool HasUnresolvedAbility(ObjectRef source, Func<TriggeredAbility, bool>? filter = null)
    {
        bool Matches(Majik.Core.Stack.IStackObject item) => item is TriggeredAbility
            { SourceObject: { } origin } ability && origin == source && !ability.IsStackCopy
            && (filter is null || filter(ability));
        return _pending.Any(Matches) || _stack.GetAll().Any(Matches);
    }

    /// <summary>CR 704.5t — whether an ability whose source is <paramref name="source"/> has
    /// triggered and not yet left the stack: waiting, being put on the stack or on it.</summary>
    internal bool HasUnresolvedFrom(object source)
    {
        bool From(ITriggeredAbility ability) => ReferenceEquals(ability.Source, source);
        return _pending.Any(From) || _announcing.Any(From)
            || _stack.GetAll().Any(item => item is ITriggeredAbility ability && From(ability));
    }

    /// <summary>The abilities that triggered since <see cref="PendingCount"/>
    /// was <paramref name="mark"/> and wait for the stack.</summary>
    internal IReadOnlyList<ITriggeredAbility> QueuedSince(int mark) => _pending.Skip(mark).ToList();

    /// <summary>CR 734.1 — "No abilities trigger ... as a result of an undone
    /// action": these firings are not put on the stack.</summary>
    internal void Withdraw(IReadOnlyList<ITriggeredAbility> firings)
    {
        for (var i = firings.Count - 1; i >= 0; i--)
        {
            var at = _pending.FindLastIndex(t => ReferenceEquals(t, firings[i]));
            if (at < 0) continue;
            _pending.RemoveAt(at);
            if (firings[i].Condition is IRecordsTriggerFiring record) record.Withdrawn(firings[i]);
            GiveBackTurnUse(firings[i]);
            (firings[i] as TriggeredAbility)?.ForgetLatestFiring();
        }
    }

    /// <summary>
    /// CR 725.1a, 725.2a — the abilities that have triggered and wait cease to exist. Unlike
    /// <see cref="Withdraw"/> nothing is undone: each did trigger, so a limited use stays used.
    /// Registered and delayed abilities stay.
    /// </summary>
    internal void ForgetWaitingTriggers()
    {
        if (_pending.Count == 0) return;
        foreach (var firing in _pending.OfType<TriggeredAbility>())
        {
            firing.ForgetQueuedFirings();
            if (firing.ModeTurnLedger is not null) firing.DiscardModeAnnouncement();
        }
        _pending.Clear();
        _turnUses.Clear();
    }

    /// <summary>
    /// CR 734.1 — the action returned undoes what has triggered, what is owed (CR 610.3) and
    /// which delayed abilities have been used up since now. The cards are back already.
    /// </summary>
    internal Action<IEnumerable<ICard>> RememberForReversal()
    {
        var waiting = _pending.ToList();
        var delayed = _abilities.OfType<DelayedTriggeredAbility>().ToList();
        return restored =>
        {
            // A player who left meanwhile took theirs out (CR 800.4d); the order of the rest stands.
            var still = 0;
            foreach (var ability in waiting)
                if (still < _pending.Count && ReferenceEquals(_pending[still], ability)) still++;
            Withdraw(QueuedSince(still));
            foreach (var firing in _pending.Concat(_announcing).OfType<TriggeredAbility>())
                firing.RestoreModeTurnLedgerAfterReversal();
            _returns.Clear();
            foreach (var ability in delayed) AddAbility(ability);
            foreach (var card in restored)
                if (_boundCards.Contains(card)) SyncCardRegistration(card);
        };
    }

    public bool IsRegistered(ITriggeredAbility ability) => _abilities.Contains(ability);

    /// <summary>Add to the registered set, marking the snapshot dirty if membership changed.</summary>
    private void AddAbility(ITriggeredAbility ability)
    {
        var timing = ability.Condition.ZoneTiming;
        if (!_abilities.Add(ability)) return;
        if (ability.Condition is TriggerDef.BlockChangeCondition) _blockChangeListeners++;
        if (ability is TriggeredAbility { Definition.When: TriggerDef.WatchedDamage } damage)
            AddDamageWatch(damage);
        if (ability is TriggeredAbility trigger && ForCombatForecast(trigger))
        {
            (_combatForecastTriggers ??= []).Add(trigger);
            if (BlockKeywordForecast.ChangesSize(trigger.Definition)) _blockSizeListeners++;
            if (ForecastsCombatEnd(trigger.Definition)) _delayedCombatForecastCount++;
            if (trigger.Definition?.When is TriggerDef.BecomesTapped { WatchesHostTaps: true }) _hostTapListeners++;
            if (trigger.Definition?.CombatForecast is { } rule)
            {
                _watchedCombatCount++;
                if (rule.ValuesDeclaration) _declarationForecastCount++;
            }
            else if (trigger.KeywordName == Myriad.Keyword) _watchedCombatCount++;
        }
        if (ability is TriggeredAbility state && state.Condition is StateChangeTriggerCondition)
        {
            (_stateTriggers ??= []).Add(state);
            _stateTriggerSnapshot = null;
        }
        _abilitiesDirty = true;
        if (timing == ZoneTriggerTiming.LookBack && _lookBack.Add(ability))
        {
            _lookBackSnapshot = null;
            if (ability is TriggeredAbility departure && DepartureConditions.Forecasts(departure.Definition)) _watchedDepartures++;
            if (ability is TriggeredAbility { Definition.If: ConditionDef.DamageToDepartingPermanent }) _damageDepartures++;
        }
        if (ability.Condition is IAbilityTriggeredCondition) _onAnotherTriggering++;
        if (ability.Condition.EventType == typeof(SpellManaPayment)) _onSpellManaPayment++;
        if (ability.Condition.EventType == typeof(TargetsChosenEvent)) _onTargetsChosen++;
        if (ability.Condition.EventType == typeof(DamageReceivedEvent))
        {
            _onDamageReceived++;
            if (UsesDamageAmount(ability)) _onCountedDamageReceived++;
        }
        if (ability.Condition.EventType == typeof(DamageDealtBySourceEvent)) _onDamageDealt++;
        if (ability.Condition.EventType == typeof(LandPlayedEvent)) _onLandPlayed++;
        if (ability.Condition.EventType == typeof(AttackedTargetEvent)) _onAttackedTarget++;
    }

    /// <summary>Remove from the registered set, marking the snapshot dirty if membership changed.</summary>
    private bool RemoveAbility(ITriggeredAbility ability)
    {
        if (_abilities.Remove(ability))
        {
            if (ability.Condition is TriggerDef.BlockChangeCondition) _blockChangeListeners--;
            if (ability is TriggeredAbility { Definition.When: TriggerDef.WatchedDamage } damage)
                RemoveDamageWatch(damage);
            _abilitiesDirty = true;
            if (ability is TriggeredAbility trigger && _combatForecastTriggers?.Remove(trigger) == true)
            {
                if (trigger.Definition?.CombatForecast is { } rule)
                {
                    _watchedCombatCount--;
                    if (rule.ValuesDeclaration) _declarationForecastCount--;
                }
                else if (trigger.KeywordName == Myriad.Keyword) _watchedCombatCount--;
                if (BlockKeywordForecast.ChangesSize(trigger.Definition)) _blockSizeListeners--;
                if (ForecastsCombatEnd(trigger.Definition)) _delayedCombatForecastCount--;
                if (trigger.Definition?.When is TriggerDef.BecomesTapped { WatchesHostTaps: true }) _hostTapListeners--;
            }
            if (ability is TriggeredAbility state && _stateTriggers?.Remove(state) == true)
                _stateTriggerSnapshot = null;
            if (_lookBack.Remove(ability))
            {
                _lookBackSnapshot = null;
                if (ability is TriggeredAbility departure && DepartureConditions.Forecasts(departure.Definition)) _watchedDepartures--;
                if (ability is TriggeredAbility { Definition.If: ConditionDef.DamageToDepartingPermanent }) _damageDepartures--;
            }
            if (ability.Condition is IAbilityTriggeredCondition) _onAnotherTriggering--;
            if (ability.Condition.EventType == typeof(SpellManaPayment)) _onSpellManaPayment--;
            if (ability.Condition.EventType == typeof(TargetsChosenEvent)) _onTargetsChosen--;
            if (ability.Condition.EventType == typeof(DamageReceivedEvent))
            {
                _onDamageReceived--;
                if (UsesDamageAmount(ability)) _onCountedDamageReceived--;
            }
            if (ability.Condition.EventType == typeof(DamageDealtBySourceEvent)) _onDamageDealt--;
            if (ability.Condition.EventType == typeof(LandPlayedEvent)) _onLandPlayed--;
            if (ability.Condition.EventType == typeof(AttackedTargetEvent)) _onAttackedTarget--;
            return true;
        }
        return false;
    }

    internal Effects.ContinuousEffectsService? Layers { get; init; }

    /// <summary>Rebuild the cached snapshot if a mutator marked it dirty since the last capture.</summary>
    private ITriggeredAbility[] AbilitiesSnapshot()
    {
        Layers?.SyncConditionalTriggers(this);
        if (_abilitiesDirty)
        {
            _abilitiesSnapshot = _abilities.Count == 0
                ? Array.Empty<ITriggeredAbility>()
                : _abilities.ToArray();
            _tappedMana = _abilitiesSnapshot.OfType<TappedForManaAbility>().ToArray();
            _addedMana = _abilitiesSnapshot.OfType<ManaAddedAbility>().ToArray();
            _abilitiesDirty = false;
        }
        return _abilitiesSnapshot;
    }

    /// <summary>
    /// Explicitly register an ability so it participates in evaluation. Idempotent.
    /// </summary>
    public void RegisterTriggeredAbility(ITriggeredAbility ability)
    {
        if (ability == null)
        {
            throw new ArgumentNullException(nameof(ability));
        }

        AddAbility(ability);
    }

    /// <summary>
    /// Register a delayed triggered ability (Rule 603.7). Identical to
    /// <see cref="RegisterTriggeredAbility"/> but the manager will
    /// auto-unregister the ability after it fires — UNLESS it is a
    /// turn-scoped <see cref="RepeatingDelayedTriggeredAbility"/>
    /// (CR 603.7e), which stays registered across fires and is torn down at
    /// end-of-turn cleanup via
    /// <see cref="ExpireTurnScopedDelayedTriggers"/>.
    /// </summary>
    public void RegisterDelayed(DelayedTriggeredAbility ability)
    {
        if (ability == null)
        {
            throw new ArgumentNullException(nameof(ability));
        }

        AddAbility(ability);
    }

    /// <summary>
    /// CR 603.7e / CR 514.2 — remove every turn-scoped repeating delayed
    /// triggered ability ("until end of turn, whenever X happens, do Y").
    /// Called from <see cref="Majik.Core.Game.TurnDriver"/>'s cleanup step so
    /// these abilities stop firing once the turn that created them ends. Firings
    /// already waiting are independent and can go on the stack in cleanup (CR 514.3a).
    /// </summary>
    public void ExpireTurnScopedDelayedTriggers()
    {
        foreach (var ability in _abilities.OfType<DelayedTriggeredAbility>()
            .Where(a => a.ExpiresAtCleanup).ToList())
        {
            RemoveAbility(ability);
        }

        foreach (var ability in _abilities.OfType<TriggeredManaAbility>().Where(a => a.ExpiresAtCleanup).ToList())
            RemoveAbility(ability);
    }

    /// <summary>
    /// Place an already-triggered ability directly onto the pending queue
    /// (CR 603.3) without matching it against a game event. Used by engine
    /// surfaces that finish a reflexive trigger. The ability is drained onto the stack on the next
    /// <see cref="PutPendingTriggersOnStack"/> / <c>...Async</c> call, exactly
    /// like an event-matched trigger, so an opponent receives a priority
    /// window before it resolves.
    /// </summary>
    public void EnqueuePending(ITriggeredAbility ability) => EnqueuePending(ability, null);

    internal void EnqueuePending(ITriggeredAbility ability, TriggerSourceAtMove? source)
    {
        if (ability == null)
        {
            throw new ArgumentNullException(nameof(ability));
        }

        if (ability.Condition is CardData.Sagas.SagaChapter)
            throw new InvalidOperationException("A Saga chapter requires a matching lore counter event (CR 715.2b).");
        if (ability is TriggeredAbility firing)
        {
            // CR 603.3. Keep the identity of a separately prepared firing on its first enqueue.
            // A registration or a firing already in use needs a fresh identity.
            if (firing.HasTypedMode && (ReferenceEquals(firing, firing.RegisteredOriginal)
                || firing.HasStackedMode || firing.IsResolving || IsUnresolved(firing)))
                ability = firing = firing.NewFiring();
            firing.NameSourceObject(null, source);
        }
        Queue(ability, source);
    }

    /// <summary>
    /// Queue a triggered ability that has just triggered. CR 400.7 — its
    /// source's current object is stamped first, so the ability can tell at
    /// resolution whether that object is still the one it triggered for.
    /// </summary>
    private void Queue(ITriggeredAbility ability, TriggerSourceAtMove? source = null, ObjectState? ledgerAtMatch = null)
    {
        if (ability is TriggeredManaAbility)
            throw new InvalidOperationException("A triggered mana ability cannot use the stack (CR 605.4a).");
        if (ability is TriggeredAbility firing)
        {
            firing.NoteSourceWhenTriggered(waitsForTheStack: true, source);
            if (firing.HasModeTurnHistory)
                firing.HoldModeTurnLedger(ledgerAtMatch ?? ((Card)firing.Source).TurnLedger);
        }
        _pending.Add(ability);
        if (ability.Condition is IRecordsTriggerFiring record) record.Queued(ability);
    }

    // CR 603.2 — the waiting firings that used one of a turn's limited number,
    // with the ledger each was counted on: an undone one gives it back (CR 734.1).
    private readonly List<(ITriggeredAbility Firing, ObjectState Ledger, AbilityUseKey Key, int Turn)> _turnUses = new();

    // A manager used without a seated game still receives the start of each turn.
    private int _detachedTurn;
    private int TurnOf(ITriggeredAbility ability) => ability.Controller.Game?.TurnNumber ?? _detachedTurn;

    private bool UsedUp(TriggeredAbility ability, ObjectState ledger) =>
        ledger.TimesUsedOnTurn(ability.TurnUseKey, TurnOf(ability)) >= ability.TimesEachTurn;

    private void GiveBackTurnUse(ITriggeredAbility firing)
    {
        var at = _turnUses.FindLastIndex(use => ReferenceEquals(use.Firing, firing));
        if (at < 0) return;
        var (_, ledger, key, turn) = _turnUses[at];
        _turnUses.RemoveAt(at);
        ledger.ForgetUseOnTurn(key, turn);
    }

    /// <summary>
    /// CR 800.4a / 800.4d — <paramref name="player"/> has left the game: a
    /// triggered ability they would control is not put on the stack. The ones
    /// that have triggered and are waiting are dropped, and so are their
    /// delayed triggered abilities, which could only ever trigger for them.
    /// (The abilities of their cards are unbound as the cards leave.)
    /// </summary>
    internal void PlayerLeft(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        _pending.RemoveAll(t => ReferenceEquals(t.Controller, player));
        // Not _atOnceAfterResolution: the end of an "until" duration (CR 610.3)
        // is not an ability put on the stack, and it ends whoever has left.
        foreach (var delayed in _abilities.Where(a => a is DelayedTriggeredAbility
            or TriggeredManaAbility { ExpiresAtCleanup: true }).Where(a => ReferenceEquals(a.Controller, player)).ToList())
        {
            RemoveAbility(delayed);
        }
    }

    /// <summary>The abilities that have triggered and are not on the stack yet,
    /// and the delayed ones still to trigger.</summary>
    internal IEnumerable<ITriggeredAbility> WaitingOrDelayed =>
        _pending.Concat(_abilities.Where(a => a is DelayedTriggeredAbility or TriggeredManaAbility { ExpiresAtCleanup: true }));

    /// <summary>Whether a delayed ability matches; <paramref name="matches"/> is told whether it has triggered already
    /// (CR 603.2, 603.7b).</summary>
    internal bool AnyDelayed<T>(T state, Func<DelayedTriggeredAbility, T, bool, bool> matches)
    {
        foreach (var trigger in _pending)
            if (trigger is DelayedTriggeredAbility pending && matches(pending, state, true)) return true;
        foreach (var trigger in _abilities)
            if (trigger is DelayedTriggeredAbility waiting && matches(waiting, state, false)) return true;
        return false;
    }

    private readonly Queue<IReadOnlyList<Primitives.DepartureHold>> _returns = new();
    internal Func<Player, GameContext>? ReturnView { get; set; }

    // Rule 610.3d. All returns caused by the same departure event are simultaneous,
    // even when different sources held the cards or a copy ability was overwritten.
    private void QueueReturns(IReadOnlyList<CardMovedEvent> moves)
    {
        List<Primitives.DepartureHold>? returns = null;
        foreach (var move in moves)
            if (TakeDepartureHolds(move) is { } release) (returns ??= []).AddRange(release);
        if (returns is not null) QueueReturns(returns);
    }

    internal static List<Primitives.DepartureHold>? TakeDepartureHolds(CardMovedEvent move)
    {
        if (move.LastKnown is not { ReturnsOnDeparture: { } release } departed) return null;
        departed.ReturnsOnDeparture = null;
        return release;
    }

    internal void QueueReturns(List<Primitives.DepartureHold> returns)
    {
        _returns.Enqueue(returns);
        if (ActionBeforeReturn is not null) _owedBy = new System.Diagnostics.StackTrace();
    }

    private int _returning;
    private System.Diagnostics.StackTrace? _owedBy;

    /// <summary>
    /// CR 610.3 - a game action started while the immediate return of an earlier departure
    /// was still owed: what began, and where the departure was made. The awaited move makes
    /// its returns itself, so this can only come from a synchronous departure with a later
    /// instruction. The test harness fails a game on it.
    /// </summary>
    internal event Action<string, System.Diagnostics.StackTrace?>? ActionBeforeReturn;

    internal void NoteActionBeforeReturn(string action)
    {
        if (_returns.Count != 0 && _returning == 0) ActionBeforeReturn?.Invoke(action, _owedBy);
    }

    /// <summary>A checkpoint of the game (a pass of state-based actions, triggers going onto
    /// the stack) begins: whatever is still owed comes first.</summary>
    internal ValueTask SettleReturnsAsync(string checkpoint, CancellationToken ct)
    {
        NoteActionBeforeReturn(checkpoint);
        return DrainReturnsAsync(ct: ct);
    }

    /// <summary>CR 610.3d. The producer awaits the consequences after publishing the complete event.</summary>
    internal async ValueTask DrainReturnsAsync(ResolutionContext? ctx = null, CancellationToken ct = default)
    {
        while (_returns.TryDequeue(out var holds))
        {
            var pending = holds.Where(hold => hold.CanReturn).ToArray();
            if (pending.Length == 0) continue;
            var owner = pending[0].Owner;
            var zones = ZoneServiceRegistry.Get(owner) ?? Game.GameBuilder.BuildDetached().Services.Zones;
            var context = ctx is { Controller: not null } ? ctx
                : ResolutionContext.For(owner, null, ReturnView?.Invoke(owner), chosenTargets: null, ctx?.Ct ?? ct);
            context.Ct.ThrowIfCancellationRequested();
            _returning++;
            try
            {
                await zones.CommitReturnsAsync(pending.Select(hold => hold.Move).ToArray(), context).ConfigureAwait(false);
            }
            finally { _returning--; }
        }
    }

    /// <summary>
    /// CR 113.7a, 603.10a — <paramref name="ability"/> is no longer an ability of
    /// its source (a layer 6 grant has ended), so it triggers no more. Unlike
    /// <see cref="UnregisterTriggeredAbility"/> it keeps what has triggered
    /// already: that is on its way to the stack and does not depend on its source.
    /// A leaves-the-battlefield ability still looks back at the move that took its
    /// bearer away, through the bearer's last known information
    /// before the event (CR 603.10a).
    /// </summary>
    internal void RetireTriggeredAbility(ITriggeredAbility ability) => RemoveAbility(ability);

    public void UnregisterTriggeredAbility(ITriggeredAbility ability)
    {
        if (ability == null)
        {
            return;
        }

        RemoveAbility(ability);
        _pending.RemoveAll(t => ReferenceEquals(t, ability)
            || (ability is TriggeredAbility { HasTypedMode: true } registered
                && t is TriggeredAbility firing && firing.IsFiringOf(registered)));
        (ability as TriggeredAbility)?.ForgetQueuedFirings();
    }

    /// <summary>
    /// Track a card so its triggered abilities are auto-registered when it sits
    /// in any of their ActiveZones and unregistered when it leaves all of them.
    /// </summary>
    public void BindCard(ICard card)
    {
        if (card == null)
        {
            throw new ArgumentNullException(nameof(card));
        }

        _boundCards.Add(card);
        SyncCardRegistration(card);
    }

    /// <summary>Stop tracking a card that has left the game. Its abilities
    /// that already triggered are independent of it (CR 113.7a, 603.3a).
    /// <see cref="PlayerLeft"/> removes the departing controller's firings.
    /// </summary>
    public void UnbindCard(ICard card)
    {
        if (card == null)
        {
            return;
        }

        _boundCards.Remove(card);
        foreach (var ability in OfEveryFace(card))
        {
            RetireTriggeredAbility(ability);
        }
    }

    /// <summary>
    /// Evaluate triggers for a game event. Matching abilities are added to the
    /// pending queue; nothing is pushed onto the stack here (Rule 603.3).
    /// </summary>
    public void EvaluateTriggers(GameEvent gameEvent) => EvaluateTriggers(gameEvent, null);

    private List<GameEvent>? _afterDurations;

    // As for zone arrivals, retain each match on the settled board before
    // publishing any firing. In particular, a stun replacement contributes
    // a counter removal to the same event as the other untaps (CR 614.6).
    internal void MatchAfterDurations()
    {
        if (_afterDurations is not { } occurrences) return;
        _afterDurations = null;
        List<TriggerMatch> matches = [];
        foreach (var occurrence in occurrences) EvaluateTriggers(occurrence, matches);
        foreach (var match in matches) PublishMatch(match);
    }

    private int _onSpellManaPayment;
    private int _onTargetsChosen;
    private int _onDamageReceived;
    private int _onDamageDealt;
    private int _onCountedDamageReceived;

    internal bool HasDamageReceivedListeners => _onDamageReceived > 0;
    internal bool HasDamageDealtListeners => _onDamageDealt > 0;
    internal bool HasCountedDamageListeners => _onCountedDamageReceived > 0 || HasDamageDealtListeners;

    private static bool UsesDamageAmount(ITriggeredAbility ability) =>
        ability is TriggeredAbility { DefinedEffect.EventAmountNeeds: var needs } && needs.HasFlag(TriggerOffer.Amount);

    // CR 603.2, 113.7a: retain the bearer and its controller when damaged. Source-specific notices can
    // run before the simultaneous damage finishes and must not assign its firing to a later incarnation.
    internal List<TriggerMatch>? CaptureDamage(Permanent source, ObjectRef instance, bool receiving, bool combat)
    {
        var eventType = receiving ? typeof(DamageReceivedEvent) : typeof(DamageDealtBySourceEvent);
        GameEvent? occurrence = null;
        List<TriggerMatch>? matches = null;
        foreach (var ability in AbilitiesSnapshot())
        {
            if (!ReferenceEquals(ability.Source, source) || ability.Condition.EventType != eventType) continue;
            occurrence ??= receiving ? new DamageReceivedEvent(source, instance, combat)
                : new DamageDealtBySourceEvent(source, instance, combat);
            if (Match(ability, occurrence, null) is { } match) (matches ??= []).Add(match);
        }
        return matches;
    }

    internal void PublishDamageAmount(List<TriggerMatch> matches, int total)
    {
        foreach (var match in matches)
        {
            if (match.Source.Controller is { HasLost: false })
                PublishMatch(match with { Values = match.Values with { Amount = total } });
        }
    }

    internal bool HasTargetingListeners => _onTargetsChosen > 0;

    internal void CaptureTargeting(TargetsChosenEvent chosen)
    {
        chosen.MatchedBy = this;
        foreach (var ability in AbilitiesSnapshot())
            if (ability.Condition.EventType == typeof(TargetsChosenEvent) && Match(ability, chosen, null) is { } match)
                (chosen.Matches ??= []).Add(match);
    }

    // CR 601.2h, 603.2: read the firing and source now, before another cost can
    // remove the source. The cast keeps these privately until it succeeds.
    internal List<TriggerMatch>? CaptureSpellManaPayment(Player payer, int spent)
    {
        var snapshot = AbilitiesSnapshot();
        if (_onSpellManaPayment == 0) return null;

        var before = payer.ManaSpentOnSpellsThisTurn;
        var occurrence = new SpellManaPayment(payer, before, before + spent);
        List<TriggerMatch>? matches = null;
        foreach (var ability in snapshot)
            if (ability.Condition.EventType == typeof(SpellManaPayment) && Match(ability, occurrence, null) is { } match)
                (matches ??= []).Add(match);
        return matches;
    }

    internal void PublishSpellManaPayment(List<TriggerMatch> matches)
    {
        foreach (var match in matches) PublishMatch(match);
    }

    /// <summary>
    /// CR 601.2i, 603.2 — the keyword triggers an effect gave a spell as it was cast (<see cref="Rules.CastKeywordGrants"/>)
    /// trigger on the cast itself, as the spell's own do. They are no registration of any card: each is made for this
    /// cast, matched against it here, and is gone once it has triggered.
    /// </summary>
    internal void PublishCastKeywords(SpellCastEvent cast, IReadOnlyList<TriggeredAbility> granted)
    {
        foreach (var ability in granted)
            if (Match(ability, cast, null) is { } match) PublishMatch(match);
    }

    // CR 603.10f. Match on the old board and retain the source and controller of each firing.
    internal void MatchPlayerLosses(IReadOnlyList<PlayerLostEvent> losses, bool canTrigger)
    {
        foreach (var loss in losses) loss.MatchedBy = this;
        if (!canTrigger) return;
        foreach (var ability in AbilitiesSnapshot())
        {
            if (ability is not DelayedTriggeredAbility && ability.Source is Permanent { IsPhasedOut: true }) continue;
            foreach (var loss in losses)
            {
                if (!ability.Condition.EventType.IsInstanceOfType(loss) || Match(ability, loss, null) is not { } match)
                    continue;
                (loss.Matches ??= []).Add(match);
                if (ability is DelayedTriggeredAbility and not RepeatingDelayedTriggeredAbility) break;
            }
        }
    }

    private void EvaluateTriggers(GameEvent gameEvent, List<TriggerMatch>? matchesAfterChange)
    {
        if (gameEvent == null)
        {
            return;
        }

        if (gameEvent is PlayerLostEvent loss)
        {
            if (loss.Reason == LeaveReason.Draw
                || loss.Player.Game is { } game && game.Players.Count(player => !player.HasLost) < 2) return;
            if (ReferenceEquals(loss.MatchedBy, this))
            {
                if (loss.Matches is { } matches)
                {
                    loss.Matches = null;
                    foreach (var match in matches)
                        if ((match.Source.Controller ?? match.Ability.Controller) is { HasLost: false })
                            PublishMatch(match);
                }
                return;
            }
        }

        if (gameEvent is TargetsChosenEvent chosen && ReferenceEquals(chosen.MatchedBy, this))
        {
            if (chosen.Matches is { } targeting)
            {
                chosen.Matches = null;
                foreach (var match in targeting)
                    if ((match.Source.Controller ?? match.Ability.Controller) is { HasLost: false })
                        PublishMatch(match);
            }
            return;
        }

        if (gameEvent is PermanentPhasedOutEvent phased)
        {
            if (phased.Matches is { } matches)
            {
                phased.Matches = null;
                foreach (var match in matches) PublishMatch(match);
            }
            return;
        }

        // A move already carries its before/after matches from ZoneService.
        var move = gameEvent is PermanentSacrificedEvent sacrifice ? sacrifice.Move : gameEvent as CardMovedEvent;
        if (move is not null && ReferenceEquals(move.MatchedBy, this))
        {
            if (move.Matches is { } matches)
                foreach (var match in matches)
                    if (ReferenceEquals(match.Event, gameEvent)) PublishMatch(match, zoneMatch: true);
            return;
        }
        if (matchesAfterChange is null && Layers?.WaitForDurations(this) == true)
        {
            (_afterDurations ??= []).Add(gameEvent);
            return;
        }
        var snapshot = AbilitiesSnapshot();
        // CR 310.12b — a Siege's intrinsic ability comes with its subtype, not with a registration.
        if (gameEvent is CountersRemovedEvent removal && Services.SiegeDefeat.For(removal) is { } defeat)
            snapshot = [.. snapshot, defeat];
        if (gameEvent is AttackerBlockedByCreature blocked && Combat.Flanking.For(blocked) is { Length: > 0 } flanking)
            snapshot = [.. snapshot, .. flanking];
        var anotherTriggering = gameEvent as TriggeredAbilityTriggeredEvent;
        if (anotherTriggering is not null && ++_triggeringDepth > MaxTriggeringDepth)
        {
            _triggeringDepth = 0;
            throw new InvalidOperationException(
                $"Abilities that trigger on another ability triggering have triggered on each other {MaxTriggeringDepth} "
                + "times over for one event: a loop no player can end (CR 733.4).");
        }
        try
        {
            if (gameEvent is CardCycledEvent cycled) MatchCycledCard(cycled);
            EvaluateTriggers(gameEvent, snapshot, anotherTriggering, matchesAfterChange);
        }
        finally
        {
            if (anotherTriggering is not null && _triggeringDepth > 0) _triggeringDepth--;
        }
    }

    // CR 702.29c. Only the paid card is inspected, in the zone the discard actually sent it to.
    // These frames have no standing registration. Ordinary cycling watchers use the snapshot above.
    private void MatchCycledCard(CardCycledEvent cycled)
    {
        var card = cycled.Card;
        if (card is Card { HasRawSelfCycleTrigger: false }) return;
        var abilities = card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not TriggeredAbility { Definition.When: TriggerDef.SelfCycles } trigger
                || !trigger.IsActiveFace()) continue;
            var source = new TriggerSourceAtMove((card as Card)?.Ref, cycled.Player, Majik.Core.Layers.DurationHistory.Of(card));
            if (Match(trigger, cycled, source) is { } match) PublishMatch(match);
        }
    }

    // CR 603.10b. Match against the board before phasing changes presence or combat.
    internal void MatchPhaseOut(PermanentPhasedOutEvent occurrence)
    {
        foreach (var ability in AbilitiesSnapshot())
        {
            if (!ability.Condition.EventType.IsInstanceOfType(occurrence)) continue;
            TriggerSourceAtMove? before = null;
            if (ability is not DelayedTriggeredAbility && ability.Source is ICard card)
            {
                if (!TriggeredAbility.ActiveInSourceZone(ability, card)
                    || ability is TriggeredAbility trigger && !trigger.IsActiveFace()) continue;
                before = new((card as Card)?.Ref, card.Controller ?? card.Owner, Majik.Core.Layers.DurationHistory.Of(card));
            }
            if (Match(ability, occurrence, before) is { } match) (occurrence.Matches ??= []).Add(match);
        }
    }

    // Use the same look-back subjects for a public estimate without consuming a trigger.
    internal bool HasWatchedDepartures => _watchedDepartures > 0;
    internal bool HasDamageDepartures => _damageDepartures > 0;

    internal Players.Agents.DepartureWatchValue WatchedDeparture(Permanent leaving, Player viewer,
        Permanent? simultaneous = null, DepartureExchange exchange = default)
    {
        var value = new Players.Agents.DepartureWatchValue(viewer, leaving.Controller);
        if (!HasWatchedDepartures) return value;
        ZoneType? destination = null, secondDestination = null;
        var conditions = new DepartureConditions(leaving, simultaneous, null, 0, 0, exchange);
        foreach (var ability in _lookBackSnapshot ??= _lookBack.ToArray())
        {
            if (ability is not TriggeredAbility { Source: Permanent source, Definition: { } frame } trigger
                || !DepartureConditions.Forecasts(frame) || !TriggeredAbility.ActiveInSourceZone(trigger, source)
                || !trigger.IsActiveFace() || source.Controller is not { } watcher
                || trigger.OnceEachTurnLine is not null && UsedUp(trigger, source.TurnLedger)) continue;
            var first = Matches(leaving, ref destination, frame, source, watcher, conditions);
            var survives = source != leaving && source != simultaneous;
            if (first) frame.Effect.ProjectDepartureWorth(ref value, new(frame, leaving, watcher, frame.Optional, survives, source, conditions));
            if (simultaneous is not null && !(first && (frame.When is TriggerDef.ObjectLeaves { OneOrMore: true }
                    || trigger.OnceEachTurnLine is not null))
                && Matches(simultaneous, ref secondDestination, frame, source, watcher, conditions))
                frame.Effect.ProjectDepartureWorth(ref value, new(frame, simultaneous, watcher, frame.Optional, survives, source, conditions));
        }
        return value;
    }

    // The two combat damage steps announce separate batches, with the first batch's sources gone for the second.
    internal Players.Agents.DepartureWatchValue WatchedDeparture(IReadOnlyList<Permanent> leaving, Player viewer,
        int secondBatchAt = 0, DepartureExchange exchange = default)
    {
        if (leaving.Count == 1) return WatchedDeparture(leaving[0], viewer, exchange: exchange);
        var value = new Players.Agents.DepartureWatchValue(viewer, null);
        if (leaving.Count == 0 || !HasWatchedDepartures) return value;
        Span<ZoneType?> zones = leaving.Count <= 64 ? stackalloc ZoneType?[leaving.Count] : new ZoneType?[leaving.Count];
        zones.Clear();
        var firstBatch = new DepartureConditions(null, null, leaving, 0, secondBatchAt == 0 ? leaving.Count : secondBatchAt, exchange);
        var secondBatch = new DepartureConditions(null, null, leaving, secondBatchAt, leaving.Count, exchange);
        foreach (var ability in _lookBackSnapshot ??= _lookBack.ToArray())
        {
            if (ability is not TriggeredAbility { Source: Permanent source, Definition: { } frame } trigger
                || !DepartureConditions.Forecasts(frame) || !TriggeredAbility.ActiveInSourceZone(trigger, source)
                || !trigger.IsActiveFace() || source.Controller is not { } watcher
                || trigger.OnceEachTurnLine is not null && UsedUp(trigger, source.TurnLedger)) continue;
            var survives = !leaving.Contains(source);
            var matchedBatch = false;
            var sourceLeftInFirstBatch = false;
            for (var i = 0; i < leaving.Count; i++)
            {
                if (i == secondBatchAt)
                {
                    if (sourceLeftInFirstBatch) break;
                    matchedBatch = false;
                }
                var card = leaving[i];
                sourceLeftInFirstBatch |= i < secondBatchAt && card == source;
                if (matchedBatch && frame.When is TriggerDef.ObjectLeaves { OneOrMore: true }) continue;
                var conditions = i < secondBatchAt ? firstBatch : secondBatch;
                if (!Matches(card, ref zones[i], frame, source, watcher, conditions)) continue;
                frame.Effect.ProjectDepartureWorth(ref value, new(frame, card, watcher, frame.Optional, survives, source, conditions));
                matchedBatch = true;
                if (trigger.OnceEachTurnLine is not null) break;
            }
        }
        return value;
    }

    private static bool Matches(Permanent card, ref ZoneType? zone, TriggeredAbilityDef frame, Permanent source,
        Player watcher, DepartureConditions conditions)
    {
        if (card.IsPhasedOut || !DepartureConditions.Names(frame.When, source, watcher, card)) return false;
        zone ??= ReturningCreaturePolicy.IsExiledInstead(card) ? ZoneType.Exile : ZoneType.Graveyard;
        return conditions.MatchesNamed(frame, source, watcher, card, zone.Value);
    }

    // CR 603.10a. Inspect the indexed listeners once per simultaneous event.
    internal void MatchDepartures(ReadOnlySpan<CardMovedEvent> moves)
    {
        if (_lookBack.Count == 0) return;
        foreach (var ability in _lookBackSnapshot ??= _lookBack.ToArray())
        {
            if (ability is not DelayedTriggeredAbility && ability.Source is ICard card
                && !TriggeredAbility.ActiveInSourceZone(ability, card)) continue;
            if (ability is TriggeredAbility trigger && ability is not DelayedTriggeredAbility && !trigger.IsActiveFace()) continue;
            var source = ability.Source as ICard;
            var controller = ability is DelayedTriggeredAbility ? ability.Controller : source?.Controller ?? source?.Owner;
            var stamp = new TriggerSourceAtMove((source as Card)?.Ref, controller, Majik.Core.Layers.DurationHistory.Of(source));
            foreach (var move in moves)
            {
                // CR 702.26b,n, 800.4a. A phased-out permanent exiled with a leaver was not there to be seen leaving.
                if (move.Card is Permanent { IsPhasedOut: true }) continue;
                var occurrence = ability.Condition.EventType == typeof(PermanentSacrificedEvent) ? (GameEvent?)move.Sacrifice : move;
                if (occurrence is null || ability.Condition.TimingFor(occurrence) != ZoneTriggerTiming.LookBack) continue;
                if (Match(ability, occurrence, stamp) is { } match) (move.Matches ??= []).Add(match);
            }
        }
    }

    internal void MatchArrivals(CardMovedEvent move, PermanentSacrificedEvent? sacrifice)
    {
        move.MatchedBy = this;
        var snapshot = AbilitiesSnapshot();
        MatchAfter(move);
        if (sacrifice is not null) MatchAfter(sacrifice);

        void MatchAfter(GameEvent occurrence)
        {
            foreach (var ability in snapshot)
                if (ability.Condition.EventType.IsInstanceOfType(occurrence)
                    && ability.Condition.TimingFor(occurrence) is ZoneTriggerTiming.Ordinary or ZoneTriggerTiming.Arrival
                    && Match(ability, occurrence, null) is { } match)
                    (move.Matches ??= []).Add(match);
        }
    }

    internal Func<Player, IReadOnlyList<string>, int>? ChooseOccurrence { get; set; }

    // CR 603.7b. Retain exactly the chosen occurrence, including the values its
    // predicate read. Repeating delayed abilities still fire for every occurrence.
    internal void ChooseDelayedOccurrences(IReadOnlyList<ZoneService.Announcement> announcements)
    {
        var first = announcements[0];
        if (first.Moved.Simultaneous is null)
        {
            if (first.Moved.Matches is { } matches)
                for (var i = 0; i < matches.Count; i++)
                {
                    KeepCommittedArrival(matches, i, first);
                    if (matches[i].Ability is DelayedTriggeredAbility and not RepeatingDelayedTriggeredAbility)
                        RemoveAbility(matches[i].Ability);
                }
            return;
        }
        Dictionary<DelayedTriggeredAbility, List<(CardMovedEvent Move, TriggerMatch Match)>>? choices = null;
        foreach (var announcement in announcements)
        {
            var move = announcement.Moved;
            if (move.Matches is not { } matches) continue;
            for (var i = 0; i < matches.Count; i++)
            {
                KeepCommittedArrival(matches, i, announcement);
                if (matches[i].Ability is not DelayedTriggeredAbility delayed || delayed is RepeatingDelayedTriggeredAbility)
                    continue;
                choices ??= [];
                if (!choices.TryGetValue(delayed, out var occurrences)) choices.Add(delayed, occurrences = []);
                occurrences.Add((move, matches[i]));
            }
        }
        if (choices is null) return;
        foreach (var (delayed, occurrences) in choices)
        {
            RemoveAbility(delayed);
            if (occurrences.Count < 2) continue;
            var controller = delayed.Controller;
            var labels = occurrences.Select(o => o.Move.OccurrenceLabel(controller)).ToArray();
            var chosen = ChooseOccurrence?.Invoke(controller, labels) ?? 0;
            for (int i = 0; i < occurrences.Count; i++)
                if (i != chosen) occurrences[i].Move.Matches!.Remove(occurrences[i].Match);
        }
    }

    // CR 400.7e. Read the result of this commit, even if the card has moved again since.
    private static void KeepCommittedArrival(List<TriggerMatch> matches, int index, ZoneService.Announcement announcement)
    {
        var match = matches[index];
        if (match.Values.Object is not TriggeringObject.Departure
            && (match.Ability is not DelayedTriggeredAbility or RepeatingDelayedTriggeredAbility
                || match.Ability.Condition is not INamesCommittedArrival)) return;
        if (announcement.Result is not { } arrived || announcement.Moved.ArrivedCard is not Card card) return;
        var arrival = new TriggeringObject(card, arrived);
        var named = match.Values.Object is TriggeringObject.Departure departed ? departed with { Arrival = arrival } : arrival;
        matches[index] = match with { Values = match.Values with { Object = named } };
    }

    // CR 603.3b — registered abilities whose trigger condition is another
    // ability triggering: while there are none, an ability triggering is
    // evaluated against nothing.
    internal bool HasManaAdded { get { AbilitiesSnapshot(); return _addedMana.Length != 0; } }

    internal bool ManaBonusesBoundedByProduction
    {
        get
        {
            AbilitiesSnapshot();
            return _addedMana.Length == 0 && _tappedMana.All(ability => ability.OutputBoundedByProduction);
        }
    }

    // Call after proving that the payment preserves type and control. The typed
    // added-mana listener only deposits a fixed bonus for its controller (CR
    // 605.4a). Keep order if the prefix could change the chain itself.
    internal TapOrder PaymentTapOrder(Player payer, IReadOnlySet<ICard> departures,
        PaymentReadInputs changes, IEnumerable<IManaAbility>? possibleActivations, ISet<object?>? distinguished = null)
    {
        AbilitiesSnapshot();
        if (_addedMana.Length == 0) return TapOrder.Free;
        var tapSources = _tappedMana.Length == 0 ? null : possibleActivations?.Where(a => a.TapsAsCost)
            .Select(a => a.Source).ToHashSet(ReferenceEqualityComparer.Instance);
        var order = TapOrder.Free;
        foreach (var ability in _tappedMana)
        {
            if (!ability.CanSeePayersTap(payer, tapSources)) continue;
            var required = ability.PaymentOrder(departures, distinguished);
            if (required == TapOrder.Distinct) return required;
            if (required == TapOrder.Ordered) order = required;
        }

        var reachesPayer = false;
        foreach (var ability in _addedMana)
        {
            if (ability.Controller != payer) continue;
            reachesPayer = true;
            if (ability.Source is ICard source && departures.Contains(source)) return TapOrder.Distinct;
        }

        if ((reachesPayer || order != TapOrder.Free) && (_sourceSuppressions.Count != 0
            // A fixed color substitution sees only the controller and output already projected.
            || payer.Game?.Services.Replacements.Registered<ManaAddition>().Any(r => r is not ReplaceColoredMana) == true
            || Layers?.ManaTriggerRegistrationMayChange(payer, departures, changes) == true)) return TapOrder.Distinct;
        return order;
    }

    // When a reader can change a permanent's characteristics during the deposit,
    // consider even currently suppressed listeners and all prospective controllers.
    internal bool CouldStartManaChain(ValueObjects.ManaCounts output, bool tapped)
    {
        AbilitiesSnapshot();
        return _addedMana.Length != 0 && ((tapped && _tappedMana.Length != 0) ||
            _addedMana.Any(a => a.Chosen is { } color && output[color] != 0));
    }

    internal IReadOnlyList<ManaFiring> ManaFirings(ManaProduction tap)
    {
        AbilitiesSnapshot();
        return _tappedMana.Length == 0 ? [] : _tappedMana.Where(ActiveMana).Select(a => a.Match(tap)).OfType<ManaFiring>().ToArray();
    }

    internal IReadOnlyList<ManaFiring> ManaFirings(ManaAddedEvent added)
    {
        AbilitiesSnapshot();
        return _addedMana.Length == 0 ? [] : _addedMana.Where(ActiveMana).Select(a => a.Match(added)).OfType<ManaFiring>().ToArray();
    }

    private bool ActiveMana(TriggeredManaAbility a) => a.Active && !a.Controller.HasLost
        && !_sourceSuppressions.Any(s => s.Suppressed(a));

    private int _onAnotherTriggering;
    private int _triggeringDepth;
    private const int MaxTriggeringDepth = 64;

    private void EvaluateTriggers(
        GameEvent gameEvent, ITriggeredAbility[] snapshot, TriggeredAbilityTriggeredEvent? anotherTriggering,
        List<TriggerMatch>? matchesAfterChange)
    {
        foreach (var ability in snapshot)
        {
            if (!ability.Condition.EventType.IsInstanceOfType(gameEvent)) continue;
            if (anotherTriggering is not null)
            {
                // CR 603.3b — "another ability triggering": only an ability
                // with such a condition, and never for its own triggering.
                if (ability.Condition is not IAbilityTriggeredCondition) continue;
                if (ReferenceEquals(anotherTriggering.Ability, ability)
                    || (anotherTriggering.Ability is TriggeredAbility fired && ability is TriggeredAbility watcher
                        && fired.IsFiringOf(watcher)))
                {
                    continue;
                }
            }

            if (Match(ability, gameEvent, null) is not { } match) continue;
            if (matchesAfterChange is null) PublishMatch(match);
            else
            {
                matchesAfterChange.Add(match);
                if (ability is DelayedTriggeredAbility and not RepeatingDelayedTriggeredAbility) RemoveAbility(ability);
            }
        }
    }

    private TriggerMatch? Match(ITriggeredAbility ability, GameEvent occurrence, TriggerSourceAtMove? before)
    {
        var trigger = ability as TriggeredAbility;
        var previous = trigger?.Firing ?? default;
        var previousObject = trigger?.SourceObject;
        try
        {
            if (_only is { } only && ReferenceEquals(occurrence, only.Occurrence) && !only.Registrations.Contains(ability.Id))
                return null;
            if (SourceIsSuppressed(ability)) return null;
            var occurrences = 1;
            if (!(trigger?.IsTriggered(occurrence, before, out occurrences) ?? ability.IsTriggered(occurrence))) return null;
            if (before is null && CreatureEtbTriggerSuppressionCount > 0
                && occurrence is CardMovedEvent { ToZone: ZoneType.Battlefield } moved
                && CurrentCharacteristics.HasType(moved.Card, CardType.Creature)) return null;
            trigger?.NameSourceObject(occurrence, before);
            var source = MatchSource(ability, before);
            if (!(trigger?.CanBePutOnStack(source, occurrence) ?? ability.CanBePutOnStack())) return null;
            // CR 603.2 — "triggers only once each turn", of the object that is
            // the source now: one that looks back at its own departure is
            // matched before the move and counted after it (CR 603.10a).
            ObjectState? ledger = null;
            if (trigger is { OnceEachTurnLine: not null } or { HasModeTurnHistory: true })
            {
                ledger = (trigger.Source as Card ?? throw new InvalidOperationException(
                    $"{trigger} needs a card's turn history.")).TurnLedger;
                if (trigger.OnceEachTurnLine is not null && UsedUp(trigger, ledger)) return null;
            }
            var count = Layers?.HasTriggerCountRules == true
                ? ContinuousEffectsService.TriggerCountFor(trigger, occurrence, source, lookingBack: before is not null)
                : default;
            if (count.Denied) return null;
            return new TriggerMatch(ability, occurrence, trigger?.Firing ?? default, source, ledger, occurrences,
                count.Additional);
        }
        finally
        {
            trigger?.RestoreFiring(previous);
            trigger?.RestoreSourceObject(previousObject);
        }
    }

    // CR 603.3a, 603.4 — ask the condition for the source and controller of this match.
    // Queue the same snapshot so both checks belong to that firing.
    private static TriggerSourceAtMove MatchSource(ITriggeredAbility ability, TriggerSourceAtMove? before = null)
    {
        var trigger = ability as TriggeredAbility;
        return new(trigger?.SourceObject, before?.Controller ?? trigger?.ControllerNow(),
            before?.History ?? Majik.Core.Layers.DurationHistory.Of(ability.Source));
    }

    private void PublishMatch(TriggerMatch match, bool zoneMatch = false)
    {
        for (var occurrence = 0; occurrence < match.Occurrences; occurrence++)
        {
            if (AlreadyCountedInBatch(match, out var additional)) return;

            // CR 603.2c-d. Deduplicate the cause, then announce each firing independently.
            for (var firing = 0; firing <= additional; firing++)
                PublishOccurrence(match, zoneMatch, occurrence);
        }
    }

    private static bool AlreadyCountedInBatch(TriggerMatch match, out int additional)
    {
        additional = match.AdditionalFirings;
        if (match.Ability.Condition is not IBatchedTriggerCondition batched) return false;
        var move = match.Event as CardMovedEvent ?? (match.Event as PermanentSacrificedEvent)?.Move;
        if (move?.Simultaneous is { } group)
        {
            if (!group.FirstOccurrenceOf(match.Ability)) return true;
            additional += group.TakeAdditionalFirings(match.Ability);
        }
        return match.Event is DiscardedEvent discard
            && !discard.Together.FirstOccurrenceOf(match.Ability, batched.AcrossPlayers ? null : discard.Player);
    }

    private void PublishOccurrence(TriggerMatch match, bool zoneMatch, int occurrence)
    {
        var ability = match.Ability;
        // CR 603.2 — two events may both have matched before either was counted.
        if (match.TurnLedger is { } counted && ability is TriggeredAbility { OnceEachTurnLine: not null } limited
            && UsedUp(limited, counted)) return;
        ITriggeredAbility firing = ability;
        if (ability is TriggeredAbility registered)
        {
            var trigger = registered is RepeatingDelayedTriggeredAbility { Program: TriggerProgram.RepeatingProgram }
                || registered.HasTypedMode ? registered.NewFiring() : NextFiringOf(registered);
            var values = match.Values with { ChoiceCircle = BotChoiceCircle.FromResolution(trigger, match.Event) };
            if (match.Event is TargetsChosenEvent chosen
                && (trigger.Condition is not PermanentsBecomeTargetsCondition becomes || becomes.KeepsTargetingEntry(trigger)))
                values = values with { TargetingEntry = chosen.TargetingEntry };
            // CR 603.2c: each permanent that became a target is its own firing's "that creature".
            if (values.Objects is { } named && trigger.Condition is PermanentsBecomeTargetsCondition)
                values = values with { Object = named[occurrence], Objects = null };
            trigger.RestoreFiring(values);
            trigger.RestoreSourceObject(match.Source.Object);
            if (ability.Condition is BatchedTriggerCondition batch) batch.CaptureFiring?.Invoke(match.Event, trigger);
            firing = trigger;
        }
        if (match.TurnLedger is { } ledger && ability is TriggeredAbility { OnceEachTurnLine: not null } countedAbility)
        {
            var (key, turn) = (countedAbility.TurnUseKey, TurnOf(ability));
            ledger.NoteUsedOnTurn(key, turn);
            _turnUses.Add((firing, ledger, key, turn));
        }
        Queue(firing, match.Source, match.TurnLedger);
        if (!zoneMatch && ability is DelayedTriggeredAbility and not RepeatingDelayedTriggeredAbility) RemoveAbility(ability);
        _eventBus?.Publish(new TriggeredAbilityTriggeredEvent(firing, match.Event));
    }

    /// <summary>The ability itself when no firing of it waits or is on the stack, else a firing of its own (CR 603.3).
    /// A firing that was dropped on its way to the stack (CR 603.3d, 800.4d) leaves the ability nothing of its source: the
    /// next one is about the object the source is then (CR 400.7).</summary>
    private TriggeredAbility NextFiringOf(TriggeredAbility registered)
    {
        if (IsUnresolved(registered)) return registered.NewFiring();
        registered.ForgetQueuedFirings();
        return registered;
    }

    /// <summary>#4130 — the ability is pending, being announced or on the stack.</summary>
    private bool IsUnresolved(TriggeredAbility ability) =>
        ability.BeingAnnounced || _pending.Any(p => IsOrRestores(p, ability))
        || (_announcing.Count != 0 && _announcing.Any(p => IsOrRestores(p, ability)))
        || _stack.GetAll().Any(o => IsOrRestores(o, ability));

    /// <summary>CR 603.8 — a firing of this state trigger for <paramref name="source"/> is pending, being
    /// announced or on the stack.</summary>
    private bool IsUnresolvedFor(TriggeredAbility ability, ObjectRef? source)
    {
        bool Waits(object? o) => o is TriggeredAbility firing && firing.IsFiringOf(ability) && firing.SourceObject == source;
        return _pending.Any(Waits) || _announcing.Any(Waits) || Waits(_stack.ResolvingStillOnStack)
            || _stack.GetAll().Any(Waits);
    }

    // A restored firing stands in for the registration's occurrence when it retains that identity
    // (#6048, CR 603.8).
    // A later NewFiring has an id of its own.
    private static bool IsOrRestores(object firing, TriggeredAbility ability) =>
        ReferenceEquals(firing, ability)
        || (firing is TriggeredAbility { IsRestoredOccurrence: true } occurrence
            && occurrence.Id == ability.Id && occurrence.IsFiringOf(ability));

    // CR 603.2c, 603.3b. A departure or immediate return can trigger the same
    // ability again while its first firing is between the queue and the stack.
    // Reserve the whole extracted batch, including seats still waiting to order.
    private sealed class Announcements : IDisposable
    {
        private readonly TriggerManager _owner;
        internal readonly Announcements? Previous;
        internal readonly int Start, End;
        internal int Next;

        public Announcements(TriggerManager owner, IReadOnlyList<TriggerGroup> groups)
        {
            _owner = owner;
            Previous = owner._announcement;
            owner._announcement = this;
            Start = Next = owner._announcing.Count;
            foreach (var group in groups) owner._announcing.AddRange(group.Abilities);
            End = owner._announcing.Count;
            Mark(true);
        }

        // Until the order is chosen the first waiting occurrence stands for the group. From
        // then on use the actual push order, advancing before Put publishes its first event.
        internal void Order(IReadOnlyList<ITriggeredAbility> ordered)
        {
            for (var i = 0; i < ordered.Count; i++) _owner._announcing[Next + i] = ordered[i];
        }

        public void Dispose()
        {
            Mark(false);
            _owner._announcing.RemoveRange(Start, End - Start);
            _owner._announcement = Previous;
        }

        private void Mark(bool announcing)
        {
            for (var i = Start; i < End; i++)
                if (_owner._announcing[i] is TriggeredAbility firing)
                {
                    firing.BeingAnnounced = announcing;
                    if (!announcing && firing.ModeTurnLedger is not null) firing.DiscardModeAnnouncement();
                }
        }
    }

    /// <summary>
    /// CR 101.4 — the game's players in turn order: what the abilities waiting
    /// here are put on the stack by (<see cref="ApnapOrdering.Triggers"/>).
    /// The game that owns this manager sets it as it seats its players. Null
    /// (a manager built by hand, with no game): the active player first, then
    /// the other controllers in the order their abilities triggered.
    /// </summary>
    public IReadOnlyList<Player>? TurnOrder { get; set; }

    /// <summary>
    /// CR 603.3b — the abilities waiting here, grouped as they go on the stack:
    /// each player's in APNAP order, and after all of those each player's
    /// abilities that triggered on another ability triggering, again in APNAP
    /// order. The one order both drains use.
    /// </summary>
    private IReadOnlyList<TriggerGroup> PendingInStackOrder(Player activePlayer, IReadOnlyList<Player>? turnOrder)
    {
        // CR 800.4d — an ability a player who has left the game would control
        // is not put on the stack.
        _pending.RemoveAll(t => t.Controller is { HasLost: true });
        var order = TurnOrder ?? turnOrder;
        if (order is null)
        {
            var controllers = new List<Player> { activePlayer };
            foreach (var ability in _pending)
            {
                if (ability.Controller is { } controller && !controllers.Contains(controller)) controllers.Add(controller);
            }
            order = controllers;
        }
        return ApnapOrdering.Triggers(_pending, order, activePlayer);
    }

    /// <summary>
    /// Drain pending triggers onto the stack in APNAP order (Rule 603.3b):
    /// each player's in turn order from the active player, then the abilities
    /// that triggered on another ability triggering in the same order. Push
    /// order ensures the last pushed ends up on top, so within a player the
    /// earliest-fired trigger resolves last.
    /// </summary>
    public void PutPendingTriggersOnStack(Player activePlayer)
    {
        if (activePlayer == null)
        {
            throw new ArgumentNullException(nameof(activePlayer));
        }

        if (_pending.Count == 0)
        {
            return;
        }

        var groups = PendingInStackOrder(activePlayer, turnOrder: null);
        using var announcements = new Announcements(this, groups);
        _pending.Clear();
        _turnUses.Clear();

        foreach (var group in groups)
        {
            var ordered = group.InTimestampOrder();
            announcements.Order(ordered);
            foreach (var ability in ordered)
            {
                announcements.Next++;
                // CR 603.3c: the synchronous drain has no agent to announce a typed mode.
                if (ability is TriggeredAbility { HasTypedMode: true } modal)
                {
                    modal.DiscardModeAnnouncement();
                    continue;
                }
                Majik.Core.Stack.OntoTheStack.Put(_stack, ability, _eventBus);
            }
        }
    }

    private List<TriggeredAbility>? _stateTriggers;
    private TriggeredAbility[]? _stateTriggerSnapshot;
    private bool _checkingStateTriggers;

    internal bool HasStateChangeTriggers => _stateTriggers is { Count: > 0 };

    /// <summary>CR 603.8. Sample the settled board as it changes, and check again before priority
    /// after a firing has resolved or been countered.</summary>
    public void EvaluateStateChangeTriggers()
    {
        if (!HasStateChangeTriggers || _checkingStateTriggers) return;
        _checkingStateTriggers = true;
        try { QueueStateChangeTriggers(); }
        finally { _checkingStateTriggers = false; }
    }

    private void QueueStateChangeTriggers()
    {
        var snapshot = _stateTriggerSnapshot ??= _stateTriggers!.ToArray();
        foreach (var state in snapshot)
        {
            // CR 603.8, 400.7: what waits is the firing of one object. A source that left and returned is another.
            // CR 702.26b: a phased-out source triggers on no state. It is asked again once it is back.
            if (!_abilities.Contains(state) || state.Source is ICard card && !TriggeredAbility.ActiveInSourceZone(state, card)
                || !state.IsActiveFace() || IsUnresolvedFor(state, (state.Source as Card)?.Ref)
                || !((StateChangeTriggerCondition)state.Condition).Holds())
            {
                continue;
            }

            if (SourceIsSuppressed(state))
            {
                continue;
            }
            // An earlier object's firing still waits: this one is its own.
            var firing = NextFiringOf(state);
            firing.NameSourceObject(null);
            var source = MatchSource(firing);
            if (!firing.CanBePutOnStack(source))
            {
                continue;
            }

            Queue(firing, source);
        }
    }

    private static IReadOnlyList<Player>? SeatsOf(GameContext? ctx) => ctx?.AllPlayers;

    /// <summary>
    /// Async variant of <see cref="PutPendingTriggersOnStack"/>. Within each
    /// controller's group, the player's agent decides order (Rule 603.3b);
    /// the groups go on in APNAP order, in the rule's two parts
    /// (<see cref="ApnapOrdering.Triggers"/>). For triggers that declare
    /// <see cref="TriggeredAbility.TargetRequests"/>, the controller's agent is
    /// prompted for targets before the ability is pushed (Rule 603.3).
    /// Returns whether any ability was waiting: putting them on the stack may
    /// have made others trigger (their targets became targeted), so the caller
    /// checks state-based actions and drains again until this is false
    /// (CR 603.3b, 117.5, 704.3).
    /// </summary>
    public async Task<bool> PutPendingTriggersOnStackAsync(
        Player activePlayer,
        IReadOnlyDictionary<Player, IPlayerAgent> agents,
        GameContext ctx,
        CancellationToken ct = default)
    {
        if (activePlayer == null) throw new ArgumentNullException(nameof(activePlayer));
        if (agents == null) throw new ArgumentNullException(nameof(agents));

        NoteActionBeforeReturn("triggered abilities go onto the stack");

        if (_pending.Count == 0)
        {
            return false;
        }

        // CR 603.3b — each player in APNAP order, then the abilities that
        // triggered on another ability triggering, each player in APNAP order
        // again. The seats are the context's when no game gave them.
        var groups = PendingInStackOrder(activePlayer, SeatsOf(ctx));
        using var announcements = new Announcements(this, groups);
        _pending.Clear();
        _turnUses.Clear();

        foreach (var group in groups)
        {
            var start = announcements.Next;
            var end = start + group.Abilities.Count;
            // A previous controller's choice may have allowed another seat to leave (CR 800.4d).
            if (group.Controller.HasLost)
            {
                announcements.Next = end;
                continue;
            }
            // In the order they triggered, unless their controller orders
            // them; with nobody to answer for the controller, by timestamp.
            agents.TryGetValue(group.Controller, out var agent);
            var mine = (agent is null ? group.InTimestampOrder() : group.Abilities).ToList();
            var game = group.Controller.Game;
            var retryGame = TargetCollection.AnnouncementGame(group.Controller);
            if (agent != null && mine.Count > 1)
            {
                // CR 603.3b. Keep an accepted order of the same firings.
                var question = new ChooseOrder<ITriggeredAbility>(group.Controller,
                    new DecisionContext(DecisionReason.TriggerOrder) { View = ctx }, mine)
                    { RetryAt = retryGame is not null ? DepartureBoundary.Trigger : default };
                while (!group.Controller.HasLost)
                {
                    IReadOnlyList<ITriggeredAbility>? ordered = null;
                    try { ordered = await AgentDecisions.Of(agent).Ask(question, ct).ConfigureAwait(false); }
                    catch (DecisionInterrupted) { }
                    await AnnouncementCheckpoint(retryGame, ordered is not null, ct).ConfigureAwait(false);
                    if (ordered is null) continue;
                    mine = ordered.ToList();
                    break;
                }
            }

            announcements.Order(mine);
            for (var i = 0; i < mine.Count; i++)
            {
                announcements.Next = start + i;
                var ability = mine[i];
                if (group.Controller.HasLost) break;
                if (ability is TriggeredAbility ta)
                {
                    if (agent is null && ta.HasTypedMode)
                    {
                        ta.DiscardModeAnnouncement();
                        continue;
                    }
                    IReadOnlyList<TargetRequest?> requests = ta.TargetRequests;
                    int? requirementTotal = null;
                    if (ta.ModeRequest is { } modeReq && agent is not null)
                    {
                        var tagged = ModeTagged(ta);
                        var modes = await AnnounceModesAsync(ta, agent, modeReq, tagged, ctx, retryGame, ct).ConfigureAwait(false);
                        if (modes.Count == 0)
                        {
                            if (ta.HasTypedMode) ta.DiscardModeAnnouncement();
                            continue;
                        }
                        ta.SetChosenModes(modes);
                        if (tagged && ta.HasTypedMode)
                            (requests, requirementTotal) = ta.RequestsForMode(modes);
                        else if (tagged)
                            requests = ta.TargetRequests.Select(r =>
                                modes.Contains(r.ModeIndex!.Value) ? r.AsChosenMode() : null).ToArray();
                    }

                    if (requests.Count > 0)
                    {
                        // CR 603.3d, 601.2c: "for each opponent" announces a slot for each seat.
                        var seats = TargetSeatLayout.Bind(requests, ctx, ta.Controller);
                        var division = ta.DamageDivision;
                        if (seats is not null)
                        {
                            requests = seats.Expand(requests);
                            requirementTotal = requests.Count(request => request is { MaxTargets: > 0 });
                            if (division is not null) division = division with { TargetSlotIndex = seats.PositionOf(division.TargetSlotIndex) };
                        }
                        var targets = await TargetCollection.AnnounceAsync(requests, ta.Source as ICard,
                            ctx, agent, ta.Controller, ct, requirementTotal: requirementTotal,
                            division: division, firing: ta)
                            .ConfigureAwait(false);
                        // Apply the old checkpoint for routes whose target
                        // collection does not own a retry.
                        if (retryGame is null && game is not null)
                            await game.TakeUpConcessionsAsync(DepartureBoundary.Trigger, ct).ConfigureAwait(false);
                        if (group.Controller.HasLost) break;
                        if (!targets.Possible)
                        {
                            if (ta.HasTypedMode) ta.DiscardModeAnnouncement();
                            continue; // CR 603.3d
                        }
                        if (ta.IsReflexive && requests.Where((r, i) =>
                                r is not null && targets.Targets[i].Count < r.MinTargets).Any()) continue;
                        ta.TargetSeats = seats;
                        ta.SetChosenTargets(targets.Targets);
                        ta.AnnouncedTargetCeilings = targets.Ceilings;
                        ta.SetChosenDamageDivision(targets.Division);
                    }
                    else
                    {
                        await AnnouncementCheckpoint(retryGame, answered: false, ct).ConfigureAwait(false);
                    }
                }
                else
                {
                    await AnnouncementCheckpoint(retryGame, answered: false, ct).ConfigureAwait(false);
                }
                if (group.Controller.HasLost) break;
                if (game is { Players.Count: > 2 } && game.Players.Count(p => !p.HasLost) < 2) return true;

                // CR 603.3d, 601.2c — on the stack, and its targets become
                // targeted now (ward, "becomes the target of"). What that
                // triggers waits for the next pass (CR 603.3b, 117.5).
                if (ability is TriggeredAbility announced)
                {
                    if (announced.HasModeTurnHistory) announced.PrepareModeTurnUse(TurnOf(announced), ct);
                    announced.ModalPlay = ModalResolutionTrace.Capture(announced.Source as ICard,
                        announced.Controller, announced.ModeRequest?.Modes.Count ?? 0, announced.ChosenModes);
                }
                announcements.Next++;
                Majik.Core.Stack.OntoTheStack.Put(_stack, ability, _eventBus);
            }
            announcements.Next = end;
        }
        return true;
    }

    private static ValueTask<bool> AnnouncementCheckpoint(Game.Game? game, bool answered, CancellationToken ct) =>
        game?.PendingCheckpoint(DepartureBoundary.Trigger, answered) is { } point
            ? game.DrainDeparturesAsync(point, ct) : new(false);

    private async Task<IReadOnlyList<int>> AnnounceModesAsync(
        TriggeredAbility trigger, IPlayerAgent agent, ModeRequest request, bool tagged,
        GameContext view, Game.Game? retryGame, CancellationToken ct)
    {
        var controller = trigger.Controller;
        await AnnouncementCheckpoint(retryGame, answered: false, ct).ConfigureAwait(false);
        var reasons = Reasons();
        while (!controller.HasLost && reasons.Count(reason => reason is null) >= Math.Max(1, request.MinModes))
        {
            IReadOnlyList<int>? modes = null;
            try
            {
                modes = await ChooseModesForTriggerAsync(trigger, agent, controller, request, reasons, view, retryGame is not null, ct)
                    .ConfigureAwait(false);
            }
            catch (DecisionInterrupted) { }

            var changed = await AnnouncementCheckpoint(retryGame, modes is not null, ct).ConfigureAwait(false);
            if (controller.HasLost) break;
            if (changed) reasons = Reasons();
            if (modes is not null && modes.All(mode => reasons[mode] is null)) return modes;
        }
        return [];

        IReadOnlyList<string?> Reasons()
        {
            var reasons = new string?[request.Modes.Count];
            if (trigger.HasModeTurnHistory) trigger.ApplyModeTurnHistory(reasons, TurnOf(trigger));
            return tagged
                ? SpellCastFlow.ModeUnavailableReasons(request.Modes.Count, trigger.TargetRequests,
                    view.AsSeenBy(controller), TargetChooser.ForTrigger(trigger),
                    announcement: true, reasons: reasons)
                : reasons;
        }
    }

    private static bool ModeTagged(TriggeredAbility modal) =>
        modal.TargetRequests.Count > 0 && modal.TargetRequests.All(r => r.ModeIndex.HasValue);

    /// <summary>
    /// CR 700.2d / CR 603.3c — ask <paramref name="chooser"/> for the mode(s)
    /// of a modal trigger as it is put on the stack. The channel judges the
    /// choice (how many, which can be chosen). An agent that throws takes the
    /// first <see cref="ModeRequest.MinModes"/> modes that can be chosen.
    /// </summary>
    private static async Task<IReadOnlyList<int>> ChooseModesForTriggerAsync(
        TriggeredAbility trigger, IPlayerAgent agent, Player chooser, ModeRequest req, IReadOnlyList<string?> unavailable,
        GameContext ctx, bool canRetry, CancellationToken ct)
    {
        var offered = Enumerable.Range(0, req.Modes.Count).Where(i => unavailable[i] is null).ToArray();
        try
        {
            return await Majik.Core.Decisions.AgentDecisions.Of(agent).Ask(
                new Majik.Core.Decisions.ChooseOption(
                    chooser,
                    new TriggerModePolicy.Offer(trigger) { View = ctx.AsSeenBy(chooser) },
                    req.Modes,
                    req.MinModes,
                    req.MaxModes)
                {
                    Unavailable = unavailable,
                    Intents = req.ModeIntents,
                    RetryAt = canRetry ? DepartureBoundary.Trigger : default,
                },
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (DecisionInterrupted or OperationCanceledException))
        {
            // Agent hard-requires a non-null context or otherwise threw — fall
            // through to the deterministic first-N default below (same posture
            // as the factory-time PickModeAsync fallback).
        }

        // CR 700.2e — deterministic fallback: the first MinModes modes that
        // can be chosen (the caller has checked enough of them can).
        return offered.Take(req.MinModes).ToArray();
    }

    public void Clear()
    {
        if (_abilities.Count > 0) _abilitiesDirty = true;
        _abilities.Clear();
        _stateTriggers?.Clear();
        _stateTriggerSnapshot = null;
        _combatForecastTriggers?.Clear();
        _watchedCombatCount = 0;
        _declarationForecastCount = 0;
        _blockChangeListeners = 0;
        _blockSizeListeners = 0;
        _delayedCombatForecastCount = 0;
        _hostTapListeners = 0;
        _lookBack.Clear();
        _lookBackSnapshot = null;
        _watchedDepartures = 0;
        _damageDepartures = 0;
        _onAnotherTriggering = 0;
        _onTargetsChosen = 0;
        _onDamageReceived = 0;
        _onDamageDealt = 0;
        _onCountedDamageReceived = 0;
        _watchedDamage?.Clear();
        _watchedSelfDamage?.Clear();
        _watchedPlayerHits = 0;
        _watchedPlayerPoison = 0;
        _onLandPlayed = 0;
        _onAttackedTarget = 0;
        _detachedTurn = 0;
        foreach (var dropped in _pending.OfType<TriggeredAbility>()) dropped.ForgetQueuedFirings();
        _pending.Clear();
        _turnUses.Clear();
        _returns.Clear();
        _boundCards.Clear();
    }

    private void OnAnyEvent(GameEvent e)
    {
        if (e is TurnStartedEvent turn) _detachedTurn = turn.TurnNumber;

        // CR 603.3b — an ability triggering is an event only for the abilities
        // whose trigger condition is another ability triggering.
        if (e is TriggeredAbilityTriggeredEvent)
        {
            if (_onAnotherTriggering > 0) EvaluateTriggers(e);
            return;
        }

        if (_returns.Count != 0 && e is CardMovedEvent or CardDrawnEvent or LifeChangedEvent
                or Majik.Core.Domain.DomainEvents.DamageDealtEvent)
            NoteActionBeforeReturn(e is CardMovedEvent m ? $"{m.Card.Name} moves {m.FromZone} -> {m.ToZone}" : e.GetType().Name);

        // CR 610.3: a resolved exile ends when its source object leaves, independently
        // of the abilities it had when the move was announced.
        if (e is CardMovedEvent { Simultaneous: null, LastKnown.ReturnsOnDeparture: not null } single)
            QueueReturns([single]);
        else if (e is CardsMovedTogetherEvent batch)
            QueueReturns(batch.Moves.Moves);

        // Register the arriving objects together, before any entry is read (CR 603.6a).
        // The before-event snapshot already holds the abilities that look back (CR 603.10a).
        if (e is CardsMovedTogetherEvent together)
        {
            _batches?.Remove(together.Moves);
        }
        else if (e is CardMovedEvent moved && !ReferenceEquals(moved.MatchedBy, this))
        {
            if (moved.Simultaneous is not { } batch)
            {
                RegisterArrival(moved);
            }
            else if ((_batches ??= new()).Add(batch))
            {
                foreach (var move in batch.Moves) RegisterArrival(move);
            }
        }

        EvaluateTriggers(e);
    }

    private HashSet<SimultaneousMoves>? _batches;

    private int _onLandPlayed;
    private int _onAttackedTarget;

    internal bool WatchesAttackedTargets => _onAttackedTarget != 0;

    internal void MatchAttackedTargets(AttackersDeclaredEvent declaration,
        IReadOnlyList<AttackerDeclaration> attackers)
    {
        if (!WatchesAttackedTargets) return;
        foreach (var group in AttackedTargetEvent.Of(declaration, attackers))
            EvaluateTriggers(group);
    }

    internal void ReportLandPlayed(Player player, ICard land)
    {
        if (_onLandPlayed != 0) EvaluateTriggers(new LandPlayedEvent(player, land));
    }

    internal void RegisterArrival(CardMovedEvent move)
    {
        if (move.RevealedCard is not null)
        {
            foreach (var ability in OfEveryFace(move.DepartedCard)) RemoveAbility(ability);
        }

        var card = move.ArrivedCard;
        if (SyncCardRegistration(card)) _boundCards.Add(card);
    }

    /// <summary>A transforming card's triggered abilities of both faces are
    /// registered; the one on the face that is not up never triggers
    /// (<see cref="TriggeredAbility.IsActiveFace"/>).</summary>
    private static IEnumerable<ITriggeredAbility> OfEveryFace(ICard card) =>
        (card is Card concrete ? concrete.AbilitiesOfEveryFace : card.Abilities).OfType<ITriggeredAbility>();

    private bool SyncCardRegistration(ICard card)
    {
        var abilities = card is Card concrete ? concrete.AbilitiesOfEveryFace : card.Abilities;
        bool hasTrigger = false;
        for (int i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not ITriggeredAbility ability) continue;
            hasTrigger = true;
            // Physical zone controls the registration lifetime. Matching checks rules presence.
            if (ability.ActiveZones.Contains(card.Zone)) AddAbility(ability);
            else RemoveAbility(ability);
        }
        return hasTrigger;
    }
}

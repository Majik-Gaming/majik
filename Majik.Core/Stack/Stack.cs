using Majik.Core.Game;
using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Spells;
using Majik.Core.Targeting;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Stack;

/// <summary>
/// Manages the spell/ability stack.
/// Implements LIFO (Last In, First Out) structure per Magic rules.
/// </summary>
public class Stack
{
    private readonly System.Collections.Generic.Stack<IStackObject> _objects = new();
    // Parallel to _objects: the id of each stack entry. Equals the object's Id,
    // except for a repeat push of an object already on the stack (one triggered
    // ability that fired twice, CR 603.3), which gets a StackEntryIds.Repeat id.
    private readonly System.Collections.Generic.Stack<Guid> _entryIds = new();
    private readonly List<CastInProgress> _beingCast = new();

    /// <summary>
    /// CR 601.2a — spells being cast: moved to the stack, not yet pushed
    /// (see <see cref="CastInProgress"/>), oldest first. Used by snapshots
    /// and current characteristic reads, independently of <see cref="GetAll"/>.
    /// </summary>
    public IReadOnlyList<CastInProgress> BeingCast => _beingCast.ToArray();

    internal CastInProgress BeginCast(ICard card, Player caster, Guid id, Costs.IAlternativeCost? alternative = null)
    {
        var cast = new CastInProgress(card, caster, id, alternative);
        _beingCast.Add(cast);
        return cast;
    }

    internal CastInProgress? LatestCastBy(Player caster)
    {
        for (var i = _beingCast.Count - 1; i >= 0; i--)
            if (ReferenceEquals(_beingCast[i].Caster, caster)) return _beingCast[i];
        return null;
    }

    internal CastInProgress? FindCast(ICard card)
    {
        for (var i = _beingCast.Count - 1; i >= 0; i--)
            if (ReferenceEquals(_beingCast[i].Card, card)) return _beingCast[i];
        return null;
    }

    // CR 701.20a — a reveal paid with a spell follows the cast through announcement,
    // priority, and the part of resolution for which the card is still on the stack.
    internal bool HoldsCast(CastReveal reveal) =>
        _beingCast.Any(cast => ReferenceEquals(cast.Reveal, reveal))
        || _objects.OfType<Spell>().Any(spell => HoldsCast(reveal, spell))
        || HoldsCast(reveal, CurrentlyResolving as Spell)
        || HoldsCast(reveal, FinishingSpell as Spell);

    private static bool HoldsCast(CastReveal reveal, Spell? spell) =>
        spell is { Card.Zone: Zones.ZoneType.Stack } && ReferenceEquals(spell.CastReveal, reveal);

    internal ISpell? FinishingSpell { get; set; }

    internal Spell? ColorChangedSpellOf(ICard card)
    {
        if (CurrentlyResolving is Spell { ColorState: not null } resolving && ReferenceEquals(resolving.Card, card))
            return resolving;
        if (FinishingSpell is Spell { ColorState: not null } finishing && ReferenceEquals(finishing.Card, card))
            return finishing;
        foreach (var item in _objects)
            if (item is Spell { IsCopy: false, ColorState: not null } spell && ReferenceEquals(spell.Card, card))
                return spell;
        return null;
    }

    /// <summary>CR 707.12. The copy made in exile by the resolving effect, for the duration of its cast offer.</summary>
    internal ObjectRef? CardCopyOfferedFromExile { get; set; }

    internal void EndCast(ICard card) => _beingCast.RemoveAll(c => ReferenceEquals(c.Card, card));
    private readonly IEventBus? _eventBus;

    /// <summary>
    /// Whether the stack is empty.
    /// </summary>
    public bool IsEmpty => _objects.Count == 0;

    /// <summary>
    /// Number of objects on the stack.
    /// </summary>
    public int Count => _objects.Count;

    /// <summary>
    /// The top object on the stack (most recently added).
    /// </summary>
    public IStackObject? Top => _objects.Count > 0 ? _objects.Peek() : null;

    public Stack(IEventBus? eventBus = null)
    {
        _eventBus = eventBus;
    }

    /// <summary>
    /// The controller of the stack object that is CURRENTLY resolving, set by
    /// the resolution entry points (<see cref="Majik.Core.Services.StackResolver"/>,
    /// <see cref="Majik.Core.Abilities.TriggeredAbility.ResolveAsync"/>,
    /// <see cref="Majik.Core.Abilities.ActivatedAbility.ResolveAsync"/>) for the
    /// duration of that object's resolution. Read by
    /// <see cref="PublishSpellCountered"/> so a "counter" effect run during
    /// resolution can attribute the counter to "a spell or ability you
    /// control" (Baral, Chief of Compliance) without every counter caller
    /// having to thread the countering controller explicitly. Null when no
    /// object is mid-resolution.
    /// </summary>
    public Player? CurrentResolutionController { get; set; }

    /// <summary>
    /// The game's zone service, when the stack belongs to one. A spell's card
    /// leaving the stack moves through it (<see cref="Majik.Core.Spells.SpellStackExit"/>)
    /// so its zone lists, CardMovedEvent and zone-change replacements stay in
    /// step. Null for a bare test stack: the move then only updates the lists.
    /// </summary>
    public Majik.Core.Services.ZoneService? ZoneService { get; internal set; }

    /// <summary>
    /// The stack object StackResolver is resolving right now, and the stack
    /// entry id it had. Null when nothing is mid-resolution through the
    /// resolver. Read by <see cref="PublishSpellCountered"/> to name what
    /// countered a spell (SpellCounteredEvent.CounteringObject).
    /// </summary>
    public IStackObject? CurrentlyResolving { get; internal set; }

    /// <inheritdoc cref="CurrentlyResolving"/>
    public Guid? CurrentlyResolvingEntryId { get; internal set; }

    /// <summary>How many entries are below the resolving one.</summary>
    internal int CurrentlyResolvingIndex { get; set; }

    // CR 608.2n: the resolving object is popped before its instructions run, but stays on the
    // stack until its last step. A spell that moved its own card has left already, and so has what a
    // player who left the game controlled (CR 800.4a).
    internal IStackObject? ResolvingStillOnStack =>
        ResolvingExiled || CurrentlyResolving is { Controller.HasLost: true } or Spell { IsCopy: false, Card.Zone: not Zones.ZoneType.Stack }
            ? null : CurrentlyResolving;

    /// <summary>CR 725.1b — the resolving object was exiled with the stack: it has no last step
    /// (CR 608.2n). Set by <see cref="RemoveEverything"/>, scoped by the resolver.</summary>
    internal bool ResolvingExiled { get; set; }

    /// <summary>
    /// CR 725.1b — every object leaves the stack at once, the resolving one included. Returns the
    /// spells that are represented by cards, which the caller moves; the rest cease to exist.
    /// </summary>
    internal IReadOnlyList<Spell> RemoveEverything()
    {
        var spells = OnStack().OfType<Spell>().Where(static spell => !spell.IsCopy).ToList();
        if (CurrentlyResolving is not null) ResolvingExiled = true;
        var any = _objects.Count > 0;
        using (var ids = _entryIds.GetEnumerator())
            foreach (var entry in _objects)
            {
                ids.MoveNext();
                (entry as Majik.Core.Abilities.TriggeredAbility)?.ForgetStackEntry(ids.Current);
            }
        _objects.Clear();
        _entryIds.Clear();
        CurrentlyResolvingIndex = 0;
        if (any) _eventBus?.Publish(new StackClearedEvent());
        return spells;
    }

    /// <summary>
    /// CR 608.2n — every object on the stack, BOTTOM to TOP, the one resolving included: what a
    /// target is chosen or judged from and what a player is shown. <see cref="GetAll"/> is
    /// only what waits to resolve.
    /// </summary>
    public IReadOnlyList<IStackObject> OnStack() =>
        ResolvingStillOnStack is { } resolving ? WithResolving(GetAll(), resolving) : GetAll();

    /// <summary>The entry id of each of <see cref="OnStack"/>, in the same order.</summary>
    public IReadOnlyList<Guid> OnStackEntryIds() =>
        ResolvingStillOnStack is { } resolving
            ? WithResolving(GetEntryIds(), CurrentlyResolvingEntryId ?? resolving.Id)
            : GetEntryIds();

    private IReadOnlyList<T> WithResolving<T>(IReadOnlyList<T> waiting, T resolving)
    {
        var all = waiting.ToList();
        all.Insert(Math.Min(CurrentlyResolvingIndex, all.Count), resolving);
        return all.AsReadOnly();
    }

    /// <summary>Whether <paramref name="target"/> is the object resolving now: it will have left
    /// the stack before anything put on the stack meanwhile resolves (CR 608.2b, 608.2g).</summary>
    public bool IsResolving(IStackObject target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return ResolvingStillOnStack is { } resolving && (target is StackEntry e
            ? e.EntryId == CurrentlyResolvingEntryId && ReferenceEquals(e.Object, resolving)
            : ReferenceEquals(target, resolving));
    }

    /// <summary>
    /// CR 701.5 — announce that <paramref name="spell"/> was countered. Fires
    /// <see cref="Majik.Core.Domain.DomainEvents.SpellCounteredEvent"/> on the
    /// stack's event bus, attributing the counter to
    /// <see cref="CurrentResolutionController"/> (the controller of the
    /// spell/ability that is resolving and performed the counter). Called from
    /// the single counter chokepoint
    /// (<see cref="Majik.Core.CardData.OracleSpellBinder.RemoveFromStack"/>).
    /// </summary>
    internal void PublishSpellCountered(Majik.Core.Spells.ISpell spell)
    {
        if (spell is null) return;
        _eventBus?.Publish(
            new Majik.Core.Domain.DomainEvents.SpellCounteredEvent(
                spell, CurrentResolutionController)
            {
                CounteringObject = CurrentlyResolving,
                CounteringEntryId = CurrentlyResolving is null ? null : CurrentlyResolvingEntryId,
            });
    }

    /// <summary>
    /// Add an object to the top of the stack.
    /// </summary>
    public void Push(IStackObject stackObject) => Push(stackObject, default);

    internal Guid Push(IStackObject stackObject, Rules.LibraryTopProposalVisibility.Scope libraryTopSight)
    {
        if (stackObject == null)
        {
            throw new ArgumentNullException(nameof(stackObject));
        }
        if (stackObject is StackEntry)
        {
            throw new ArgumentException("A StackEntry is a target reference; push its Object.", nameof(stackObject));
        }
        if (stackObject is TriggeredAbility { HasTypedMode: true, ChosenModes: null })
            throw new InvalidOperationException("A typed modal trigger must announce a mode before using the stack (CR 603.3c).");
        if (stackObject is TriggeredAbility { HasStackedMode: true })
            throw new InvalidOperationException("A typed modal firing can enter the stack only once (CR 603.3).");

        var entryId = NextEntryId(stackObject);
        _objects.Push(stackObject);
        _entryIds.Push(entryId);
        // CR 400.7 / 603.3 — a triggered ability's per-firing source stamp
        // follows its stack entry (TriggeredAbility.SourceObject).
        (stackObject as Majik.Core.Abilities.TriggeredAbility)?.OnPutOnStack(entryId);
        NameSourceObject(stackObject);
        // CR 401.5 / 601.2i / 602.2b: the proposed spell or ability has been committed when observers see this addition.
        libraryTopSight.Dispose();
        _eventBus?.Publish(new StackObjectAddedEvent(stackObject) { EntryId = entryId });
        return entryId;
    }

    // CR 112.1 / 113.7a — the object a spell is, and the permanent an ability
    // that was not named when it was activated (a loyalty ability) comes from.
    private static void NameSourceObject(IStackObject stackObject)
    {
        if (stackObject is Majik.Core.Spells.Spell { Card: Card { Zone: Zones.ZoneType.Stack } card } spell)
        {
            spell.SourceObject ??= card.Ref;
        }
        else if (stackObject is Majik.Core.Abilities.ActivatedAbility { Source: Card { Zone: Zones.ZoneType.Battlefield } source } ability)
        {
            ability.SourceObject ??= source.Ref;
            ability.SourceHistory ??= Layers.DurationHistory.Of(source);
        }
    }

    /// <summary>
    /// The entry id of the top of the stack (see <see cref="GetEntryIds"/>),
    /// or null when the stack is empty.
    /// </summary>
    public Guid? TopEntryId => _entryIds.Count > 0 ? _entryIds.Peek() : null;

    /// <summary>
    /// The id of each stack entry, BOTTOM to TOP, parallel to
    /// <see cref="GetAll"/>. CR 603.3 — each firing of a triggered ability is
    /// its own stack object. A repeat firing of the same ability identity gets
    /// a <see cref="StackEntryIds.Repeat"/> id
    /// (the same scheme the order-triggers prompt uses) instead of sharing the
    /// first copy's id. Every other entry's id is its object's
    /// <see cref="IStackObject.Id"/>.
    /// </summary>
    public IReadOnlyList<Guid> GetEntryIds() => _entryIds.ToArray().Reverse().ToList().AsReadOnly();

    private Guid NextEntryId(IStackObject stackObject)
    {
        var copies = 0;
        // A fork can give legacy repeated occurrences separate shells with the same id.
        foreach (var o in _objects)
            if (ReferenceEquals(o, stackObject)
                || (stackObject is TriggeredAbility { IsRestoredOccurrence: true } trigger && o.Id == trigger.Id))
                copies++;
        if (copies == 0) return stackObject.Id;
        var used = new HashSet<Guid>(_entryIds);
        var id = stackObject.Id;
        for (var salt = copies; used.Contains(id); salt++) id = StackEntryIds.Repeat(stackObject.Id, salt);
        return id;
    }

    /// <summary>
    /// Remove and return the top object from the stack.
    /// </summary>
    public IStackObject? Pop()
    {
        if (_objects.Count == 0)
        {
            return null;
        }

        var entryId = _entryIds.Pop();
        var top = _objects.Pop();
        (top as Majik.Core.Abilities.TriggeredAbility)?.OnTakenFromStack(entryId);
        return top;
    }

    /// <summary>CR 112.2. Who controls the spell cast as <paramref name="card"/>; null when it is no spell here.</summary>
    internal Player? ControllerOfCast(ICard card)
    {
        foreach (var entry in _objects)
            if (entry is Spell { IsCopy: false } spell && ReferenceEquals(spell.Card, card)) return spell.Controller;
        return null;
    }

    /// <summary>The objects, top first, walked in place: for a read that
    /// copies nothing.</summary>
    internal System.Collections.Generic.Stack<IStackObject> ObjectsTopFirst => _objects;

    /// <summary>
    /// Get all objects on the stack from BOTTOM to TOP: index 0 is the first
    /// object put on the stack, the last element is the top (the object that
    /// resolves next, CR 608.1). Returns a read-only list for encapsulation.
    /// </summary>
    public IReadOnlyList<IStackObject> GetAll()
    {
        // System.Collections.Generic.Stack.ToArray() is top-first; reversed = bottom-first.
        return _objects.ToArray().Reverse().ToList().AsReadOnly();
    }

    /// <summary>
    /// Each entry waiting on the stack as a target, BOTTOM to TOP (CR 113.7, 603.3):
    /// a spell as itself (it is on the stack once), an ability as a
    /// <see cref="StackEntry"/> naming that one firing or activation.
    /// </summary>
    public IReadOnlyList<IStackObject> TargetableEntries() =>
        AsTargets(GetAll(), GetEntryIds());

    /// <summary><see cref="TargetableEntries"/> of <see cref="OnStack"/>: what "target ability" or
    /// "target spell or ability" is chosen from (CR 608.2n).</summary>
    public IReadOnlyList<IStackObject> TargetableOnStack() => AsTargets(OnStack(), OnStackEntryIds());

    private static IReadOnlyList<IStackObject> AsTargets(IReadOnlyList<IStackObject> objects, IReadOnlyList<Guid> ids) =>
        objects.Zip(ids, (o, id) => o is Majik.Core.Spells.ISpell ? o : new StackEntry(o, id))
            .ToList().AsReadOnly();

    /// <summary>
    /// Whether the target <paramref name="target"/> is on the stack: a
    /// <see cref="StackEntry"/> while that entry is, any other object while
    /// it has an entry. The resolving one is still on it (CR 608.2n).
    /// </summary>
    public bool Contains(IStackObject target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (IsResolving(target)) return true;
        if (target is StackEntry e)
            return _objects.Zip(_entryIds).Any(p => p.Second == e.EntryId && ReferenceEquals(p.First, e.Object));
        return _objects.Any(o => ReferenceEquals(o, target));
    }

    /// <summary>
    /// CR 701.5a — remove ONE entry from the stack (a counter, or a spell
    /// returned to its owner's hand): the entry a <see cref="StackEntry"/>
    /// names, or the topmost entry of any other object. In place: every other
    /// entry keeps its position, its entry id and, for a triggered ability, its
    /// firing's source stamp (CR 400.7, #4120), so an ability on the stack more
    /// than once keeps its other firings (#4200). Nothing is re-pushed, so
    /// nothing is announced as put on the stack again. Returns whether an
    /// entry was removed.
    /// </summary>
    public bool Remove(IStackObject target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var objects = _objects.ToArray();   // top first
        var ids = _entryIds.ToArray();
        var at = -1;
        for (var i = 0; i < objects.Length && at < 0; i++)
        {
            var match = target is StackEntry e
                ? ids[i] == e.EntryId && ReferenceEquals(objects[i], e.Object)
                : ReferenceEquals(objects[i], target);
            if (match) at = i;
        }
        if (at < 0) return false;
        // Below the resolving object, which a counter effect may be: what is cast next still goes above it.
        if (CurrentlyResolving is not null && objects.Length - 1 - at < CurrentlyResolvingIndex) CurrentlyResolvingIndex--;

        _objects.Clear();
        _entryIds.Clear();
        for (var i = objects.Length - 1; i >= 0; i--)
        {
            if (i == at)
            {
                (objects[i] as Majik.Core.Abilities.TriggeredAbility)?.ForgetStackEntry(ids[i]);
                continue;
            }
            _objects.Push(objects[i]);
            _entryIds.Push(ids[i]);
        }
        return true;
    }

    /// <summary>
    /// Clear all objects from the stack.
    /// </summary>
    public void Clear()
    {
        using var ids = _entryIds.GetEnumerator();
        foreach (var entry in _objects)
        {
            ids.MoveNext();
            if (entry is TriggeredAbility { HasTypedMode: true } modal) modal.ForgetStackEntry(ids.Current);
        }
        _objects.Clear();
        _entryIds.Clear();
        _eventBus?.Publish(new StackClearedEvent());
    }

    internal ImmutableArray<StackCopyIssue> CopyIssues { get; private set; } = [];

    // The registrations of the stacked triggers a copy was not given, until its resumed step has had them again.
    private ImmutableArray<Guid> _leftOut = [];

    internal ImmutableArray<Guid> TakeLeftOut()
    {
        var taken = _leftOut;
        _leftOut = [];
        return taken;
    }

    private void Install(IStackObject entry, Guid id)
    {
        _objects.Push(entry);
        _entryIds.Push(id);
    }

    // Only a spell can have both a report and an installed shell. An omitted trigger's
    // registration can fire again in an implicit copy and reuse its entry id (CR 603.3).
    // Those are distinct occurrences, even across several generations of copies.
    private IssueLog<StackCopyIssue> InheritedIssues(IEnumerable<Guid> ids,
        out Dictionary<Guid, StackCopyIssue>? shells)
    {
        shells = null;
        if (CopyIssues.IsEmpty) return new([], static issue => issue.SourceOrdinal);
        HashSet<Guid>? present = null;
        var omitted = ImmutableArray.CreateBuilder<StackCopyIssue>();
        foreach (var issue in CopyIssues)
        {
            if (issue.Kind == StackCopyKind.Spell && (present ??= new(ids)).Contains(issue.EntryId))
                (shells ??= new()).Add(issue.EntryId, issue);
            else omitted.Add(issue);
        }
        return new(omitted.ToImmutable(), static issue => issue.SourceOrdinal);
    }

    /// <summary>Restore the selected stack silently, with one index for waiting and stacked operands.</summary>
    internal ForkEntryIndex? RestoreFrom(Stack source, IReadOnlyDictionary<Guid, ICard> cards,
        IReadOnlyDictionary<Player, Player> players, SimRebinder rebinder, GameServices services,
        bool supplied = true, Stack? seated = null, TriggerManager? waiting = null)
    {
        if (source.IsEmpty)
        {
            if (!source.CopyIssues.IsEmpty) CopyIssues = source.CopyIssues;
            _leftOut = [.. source._leftOut];
            if (seated is null || ReferenceEquals(seated, source) || seated.IsEmpty
                || waiting?.WaitingNamesStackObject() != true) return null;
        }

        var binder = new TriggerBinder(cards, players, rebinder, services);
        var objects = source._objects.ToArray(); // top first
        var ids = source._entryIds.ToArray();
        var shells = new IStackObject?[objects.Length];
        var stackedNamesStackObject = Array.Exists(objects, static entry =>
            entry is TriggeredAbility trigger && trigger.NamesStackObject);
        var triggersNameStackObjects = stackedNamesStackObject || waiting?.WaitingNamesStackObject() == true;
        var entries = supplied || triggersNameStackObjects ? new ForkEntryIndex(objects.Length) : null;
        var site = supplied ? TriggerSite.StackSupplied : TriggerSite.StackSeated;
        for (var i = objects.Length - 1; i >= 0; i--)
        {
            var original = objects[i];
            shells[i] = original switch
            {
                Spell spell when supplied && binder.Seat(spell.Controller) is { } controller
                    && binder.CopyCard(spell.Card) is { } card => entries!.ExistingSpell(spell) ?? RestoreSpell(spell, card, controller, players, rebinder),
                // CR 113.7a, 602.2b: proved paid activations carry their bound effect and source into the fork.
                StackActivation activation when CanCarryPaidActivation(activation)
                    && binder.Seat(activation.Controller) is not null
                    && binder.CopyCard((ICard)activation.Source) is not null => (StackActivation?)rebinder.Rebind(activation),
                TriggeredAbility trigger => TriggerProgram.Select(trigger, site, ids[i]) switch
                {
                    TriggerCarry.Build => binder.Bind(trigger, ids[i]),
                    TriggerCarry.Rebind => binder.Rebind(trigger),
                    _ => null,
                },
                _ => null,
            };
            entries?.Add(ids[i], original, shells[i]);
        }

        // A seated spell left out of the selection is still on the live stack. It
        // must not be mistaken for a departed spell, even with an explicitly empty stack.
        if (triggersNameStackObjects && seated is not null && !ReferenceEquals(seated, source))
        {
            using var seatedIds = seated._entryIds.GetEnumerator();
            foreach (var entry in seated._objects)
            {
                seatedIds.MoveNext();
                entries!.Add(seatedIds.Current, entry, copy: null);
            }
        }

        // A ward firing can name a lower entry. Finish those bindings bottom first
        // before a spell can bind a held target to any of the trigger shells.
        if (stackedNamesStackObject)
            for (var i = objects.Length - 1; i >= 0; i--)
                if (objects[i] is TriggeredAbility trigger && trigger.NamesStackObject
                    && shells[i] is TriggeredAbility restoredTrigger && !binder.BindStackOperands(trigger, restoredTrigger, entries, ids[i]))
                {
                    entries!.Reject(ids[i]);
                    shells[i] = null;
                }

        var log = source.InheritedIssues(ids, out var prior);
        for (var i = objects.Length - 1; i >= 0; i--, log.Next())
        {
            log.Reach();
            var original = objects[i];
            var id = ids[i];
            var shell = shells[i];
            var (kind, reasons) = ClassifyCopy(original, shell, site, id);
            if (prior is not null && prior.TryGetValue(id, out var inherited)) reasons |= inherited.Reasons;
            if (original is Spell spell && shell is Spell restored)
            {
                var targetsMapped = binder.CopySpellTargets(spell, restored, entries);
                if (!targetsMapped || (spell.GiftRecipient is not null && restored.GiftRecipient is null))
                    reasons |= StackCopyReason.UnmappedOperand;
                if (restored.Program is { } program && reasons == StackCopyReason.MissingSpellProgram
                    && program.Restore(restored, services))
                    reasons = StackCopyReason.None;
            }

            if (shell is not null) Install(shell, id);
            if (reasons != StackCopyReason.None)
            {
                log.Add(new(log.Ordinal, id, kind, reasons));
                if (shell is null && original is TriggeredAbility lost) _leftOut = _leftOut.Add(lost.RegisteredOriginal.Id);
            }
        }
        CopyIssues = log.Finish();
        _leftOut = [.. _leftOut, .. source._leftOut];
        return entries;
    }

    private static (StackCopyKind Kind, StackCopyReason Reasons) ClassifyCopy(
        IStackObject original, IStackObject? shell, TriggerSite site, Guid entryId) =>
        original switch
        {
            Spell spell when site == TriggerSite.StackSupplied => (StackCopyKind.Spell, StackCopyReason.MissingSpellProgram
                | (shell is null || spell.PermanentCopy?.CreateAbilities is not null
                    ? StackCopyReason.UnmappedOperand : StackCopyReason.None)),
            TriggeredAbility trigger when shell is not null || TriggerProgram.Select(trigger, site, entryId) != TriggerCarry.Unsupported =>
                (StackCopyKind.Trigger, shell is null ? StackCopyReason.UnmappedOperand : StackCopyReason.None),
            StackActivation activation when CanCarryPaidActivation(activation) =>
                (StackCopyKind.Activation, shell is null ? StackCopyReason.UnmappedOperand : StackCopyReason.None),
            IActivatedAbility => (StackCopyKind.Activation, StackCopyReason.UnsupportedActivation),
            ITriggeredAbility => (StackCopyKind.Trigger, StackCopyReason.UnsupportedTrigger),
            ISpell => (StackCopyKind.Spell, StackCopyReason.UnsupportedType),
            _ => (StackCopyKind.Other, StackCopyReason.UnsupportedType),
        };

    private static bool CanCarryPaidActivation(StackActivation activation) =>
        activation is { IsResolving: false, Source: ICard, Targets.Count: 0, DamageDivision: null }
        && activation is
            { Definition: ActivatedAbilityDef { Targets.Count: 0, Costs: [CostDef.Mana, CostDef.DiscardSelf] },
                Effects: [ActivatedAbilityDef.BoundEffect] }
            or { Definition: ActivatedAbilityDef
                    { Targets.Count: 0, Effect: EffectDef.ReturnCostCard or EffectDef.PutOwnedCommander
                        or EffectDef.PutCounters { Who: Affected.ThisObject }
                        or EffectDef.Instructions { Steps.Count: 2 or 3 } },
                Effects: [ActivatedAbilityDef.BoundEffect] }
            or { Definition: ActivatedAbilityDef
                    {
                        Targets.Count: 0, Costs: [CostDef.TapSelf, CostDef.Life, CostDef.SacrificeSelf],
                        Effect: EffectDef.SearchForLands,
                    },
                Effects: [ActivatedAbilityDef.BoundEffect] }
            or { Definition: CyclingDef,
                Effects: [ActivatedAbilityDef.BoundEffect or Keywords.TypedCyclingFactory.SearchEffect] }
            // The fork offers its own wish or sacrifice. A sacrifice's reflexive target is chosen afterwards (CR 603.12).
            or { Effects: [ActivatedAbilityDef.BoundEffect
                { Node: EffectDef.TakeFromOutsideTheGame or EffectDef.WhenYouDo { Action: EffectDef.SacrificeOne } }] };

    internal static Spell RestoreSpell(Spell original, ICard card, Player controller,
        IReadOnlyDictionary<Player, Player> players, SimRebinder rebinder) =>
        new(card, controller, original.Id, original.Timestamp)
        {
            SourceObject = original.SourceObject,
            CastReveal = original.CastReveal,
            // CR 601.2i: the announcement is immutable. Bind only its game-local operands anew.
            Program = original.Program?.InFork(players),
            PaidAlternative = original.PaidAlternative?.InFork(players),
            ExileWhenLeavesStack = original.ExileWhenLeavesStack,
            ReturnToHandOnResolution = original.ReturnToHandOnResolution,
            ChosenX = original.ChosenX,
            // The receipt is immutable LKI: its ObjectRefs designate the same incarnations
            // in the destination's object memory and its view contains only values (CR 608.2h).
            PaidObjects = original.PaidObjects,
            CopiedManaValueBasis = original.CopiedManaValueBasis,
            CopiedSnowSource = original.CopiedSnowSource,
            // CR 707.2, 707.10: isolate the per-seat views and the permanent's
            // characteristic functions as we do for a copy on the battlefield.
            ColorState = original.ColorState,
            CopyObservation = original.RetainedCopyValues is { } retained
                ? retained.Restore(rebinder) : (ICardObservation?)rebinder.Rebind(original.CopyObservation),
            PermanentCopy = original.PermanentCopy is { CreateAbilities: null } printed
                ? (Effects.CopyEffects.Snapshot?)rebinder.Rebind(printed) : null,
            WasCastForEscape = original.WasCastForEscape,
            WasCastFromSuspend = original.WasCastFromSuspend,
            WasCastFromHand = original.WasCastFromHand,
            WasCastFromLibrary = original.WasCastFromLibrary,
            WasCastFromGraveyard = original.WasCastFromGraveyard,
            Kicks = original.Kicks,
            IntrinsicallyUncounterable = original.IntrinsicallyUncounterable,
            CannotBeCopied = original.CannotBeCopied,
            CannotBeCountered = original.CannotBeCountered,
            IsCopy = original.IsCopy,
            SquadPaid = original.SquadPaid,
            ManaSpent = original.ManaSpent,
            PostResolutionZoneOverride = original.PostResolutionZoneOverride,
            GiftRecipient = original.GiftRecipient is { } gift && players.TryGetValue(gift, out var recipient)
                ? recipient : null,
        };
}

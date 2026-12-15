using Majik.Core.Game;
using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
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
    /// (see <see cref="CastInProgress"/>), oldest first. Display data for
    /// snapshots only; not part of <see cref="GetAll"/>.
    /// </summary>
    public IReadOnlyList<CastInProgress> BeingCast => _beingCast.ToArray();

    internal CastInProgress BeginCast(ICard card, Player caster, Guid id, Costs.IAlternativeCost? alternative = null)
    {
        var cast = new CastInProgress(card, caster, id, alternative);
        _beingCast.Add(cast);
        return cast;
    }

    internal CastInProgress? FindCast(ICard card) =>
        _beingCast.LastOrDefault(c => ReferenceEquals(c.Card, card));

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
    public void Push(IStackObject stackObject)
    {
        if (stackObject == null)
        {
            throw new ArgumentNullException(nameof(stackObject));
        }
        if (stackObject is StackEntry)
        {
            throw new ArgumentException("A StackEntry is a target reference; push its Object.", nameof(stackObject));
        }

        var entryId = NextEntryId(stackObject);
        _objects.Push(stackObject);
        _entryIds.Push(entryId);
        // CR 400.7 / 603.3 — a triggered ability's per-firing source stamp
        // follows its stack entry (TriggeredAbility.SourceObject).
        (stackObject as Majik.Core.Abilities.TriggeredAbility)?.OnPutOnStack(entryId);
        NameSourceObject(stackObject);
        _eventBus?.Publish(new StackObjectAddedEvent(stackObject) { EntryId = entryId });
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
    /// its own stack object: the engine pushes the same ability object once per
    /// firing, so a repeat copy gets a <see cref="StackEntryIds.Repeat"/> id
    /// (the same scheme the order-triggers prompt uses) instead of sharing the
    /// first copy's id. Every other entry's id is its object's
    /// <see cref="IStackObject.Id"/>. Identity only: resolution still reads the
    /// shared object.
    /// </summary>
    public IReadOnlyList<Guid> GetEntryIds() => _entryIds.ToArray().Reverse().ToList().AsReadOnly();

    private Guid NextEntryId(IStackObject stackObject)
    {
        var copies = 0;
        // Repeated waiting occurrences of one object are separate shells in a fork. They
        // retain that object's id, so use the same repeat sequence as the original stack.
        foreach (var o in _objects)
            if (ReferenceEquals(o, stackObject)
                || (stackObject is TriggeredAbility { IsRestoredOccurrence: true } && o.Id == stackObject.Id))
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
    /// Each entry on the stack as a target, BOTTOM to TOP (CR 113.7, 603.3):
    /// a spell as itself (it is on the stack once), an ability as a
    /// <see cref="StackEntry"/> naming that one firing or activation.
    /// </summary>
    public IReadOnlyList<IStackObject> TargetableEntries() =>
        GetAll().Zip(GetEntryIds(), (o, id) => o is Majik.Core.Spells.ISpell ? o : new StackEntry(o, id))
            .ToList().AsReadOnly();

    /// <summary>
    /// Whether the target <paramref name="target"/> is on the stack: a
    /// <see cref="StackEntry"/> while that entry is, any other object while
    /// it has an entry.
    /// </summary>
    public bool Contains(IStackObject target)
    {
        ArgumentNullException.ThrowIfNull(target);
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
        _objects.Clear();
        _entryIds.Clear();
        _eventBus?.Publish(new StackClearedEvent());
    }

    internal ImmutableArray<StackCopyIssue> CopyIssues { get; private set; } = [];

    private void Install(IStackObject entry, Guid id)
    {
        _objects.Push(entry);
        _entryIds.Push(id);
    }

    /// <summary>CR 603.3 — a trigger carried to a copy of the game keeps, as "that
    /// spell", this game's object for it while it is on the stack. One that has left
    /// is the copy made with the firing, as it last was (CR 608.2h).</summary>
    internal void KeepCastSpellOnStack(TriggeredAbility carried)
    {
        if (carried.Firing.CastSpell is not { } cast) return;
        foreach (var entry in _objects)
        {
            if (entry is not Spell spell || spell.Id != cast.Id) continue;
            carried.SetTriggeringCastSpell(spell);
            return;
        }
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

    /// <summary>Restore the triggers on the seated stack to a copy made with no supplied stack,
    /// without announcing them again. Whatever it does not carry, a triggered ability or any other
    /// entry, is reported as <see cref="CopyIssues"/>, with what an earlier copy had already
    /// left out (#6048): the route has no supplied stack to refuse, so it is the copy's own to read.</summary>
    internal void CarryTriggersFrom(Stack live, TriggerBinder binder, Func<TriggeredAbility, TriggeredAbility> rebind)
    {
        var inherited = live.CopyIssues;
        if (live.IsEmpty && inherited.IsEmpty) return;
        var entries = live.GetAll();
        var ids = live.GetEntryIds();

        var log = live.InheritedIssues(ids, out var prior);
        for (var at = 0; at < entries.Count; at++, log.Next())
        {
            log.Reach();
            var (entry, id) = (entries[at], ids[at]);
            var reasons = StackCopyReason.None;
            var kind = StackCopyKind.Other;
            if (entry is TriggeredAbility trigger)
            {
                kind = StackCopyKind.Trigger;
                TriggeredAbility? shell = null;
                switch (TriggerProgram.Select(trigger, TriggerSite.StackSeated))
                {
                    case TriggerCarry.Rebind:
                        // A copy of the game holds no live player or card (CR 113.7a).
                        if (binder.CanRebind(trigger)) shell = rebind(trigger);
                        else reasons = StackCopyReason.UnmappedOperand;
                        break;
                    case TriggerCarry.Build:
                        shell = binder.Bind(trigger, id);
                        if (shell is null) reasons = StackCopyReason.UnmappedOperand;
                        break;
                    default:
                        reasons = StackCopyReason.UnsupportedTrigger;
                        break;
                }
                if (shell is not null) Install(shell, id);
            }
            else
            {
                // Not carried on this route (the entry has no executable form without a supplied stack).
                (kind, reasons) = entry switch
                {
                    IActivatedAbility => (StackCopyKind.Activation, StackCopyReason.UnsupportedActivation),
                    ITriggeredAbility => (StackCopyKind.Trigger, StackCopyReason.UnsupportedTrigger),
                    ISpell => (StackCopyKind.Spell, StackCopyReason.UnsupportedType),
                    _ => (StackCopyKind.Other, StackCopyReason.UnsupportedType),
                };
            }
            if (prior is not null && prior.TryGetValue(id, out var before)) reasons |= before.Reasons;
            if (reasons != StackCopyReason.None) log.Add(new(log.Ordinal, id, kind, reasons));
        }
        CopyIssues = log.Finish();
    }

    /// <summary>Restore the selected stack into this game's stack, without any live actions.</summary>
    internal void RestoreFrom(Stack source, IReadOnlyDictionary<Guid, ICard> cards,
        IReadOnlyDictionary<Player, Player> players, SimRebinder rebinder,
        GameServices services)
    {
        if (!source.IsEmpty)
            RestoreEntriesFrom(source, cards, players, rebinder, services);
        else if (!source.CopyIssues.IsEmpty)
            CopyIssues = ImmutableArray.Create(source.CopyIssues.AsSpan());
    }

    private void RestoreEntriesFrom(Stack source, IReadOnlyDictionary<Guid, ICard> cards,
        IReadOnlyDictionary<Player, Player> players, SimRebinder rebinder,
        GameServices services)
    {
        var binder = new TriggerBinder(cards, players, rebinder);
        var objects = source._objects.ToArray(); // top first
        var ids = source._entryIds.ToArray();
        var byObject = new Dictionary<IStackObject, IStackObject?>(objects.Length, ReferenceEqualityComparer.Instance);
        var byEntry = new Dictionary<Guid, IStackObject?>(objects.Length);
        for (int i = objects.Length - 1; i >= 0; i--)
        {
            var original = objects[i];
            IStackObject? shell;
            if (original is TriggeredAbility built && TriggerProgram.Select(built, TriggerSite.StackSupplied) == TriggerCarry.Build)
            {
                // Each entry is a firing of its own, though the engine can push one object for several (CR 603.3).
                shell = binder.Bind(built, ids[i]);
                // Only an entry id distinguishes two shells of the same original. A bare
                // reference to both is ambiguous and Remap must report it.
                if (!byObject.TryAdd(original, shell)) byObject[original] = null;
            }
            else if (!byObject.TryGetValue(original, out shell))
            {
                shell = original switch
                {
                    Spell spell when players.TryGetValue(spell.Controller, out var controller)
                        && CopyCard(spell.Card, spell.SourceObject) is { } card => RestoreSpell(spell, card, controller, players, rebinder),
                    TriggeredAbility trigger => RestoreTrigger(trigger, ids[i]),
                    _ => null,
                };
                byObject.Add(original, shell);
            }
            byEntry.Add(ids[i], shell);
            if (shell is not null) Install(shell, ids[i]);
            if (shell is TriggeredAbility restoredTrigger) KeepCastSpellOnStack(restoredTrigger);
        }

        var log = source.InheritedIssues(ids, out var prior);
        for (int i = objects.Length - 1; i >= 0; i--, log.Next())
        {
            log.Reach();
            var ordinal = log.Ordinal;
            var original = objects[i];
            var id = ids[i];
            var shell = byEntry[id];
            var (kind, reasons) = ClassifyCopy(original, shell);
            if (prior is not null && prior.TryGetValue(id, out var inherited)) reasons |= inherited.Reasons;
            if (original is Spell spell && shell is Spell restored)
            {
                if (spell.GiftRecipient is not null && restored.GiftRecipient is null)
                    reasons |= StackCopyReason.UnmappedOperand;
                spell.CopyTargetsInto(restored, Remap, target => new Target(target.Id, target.TargetType,
                    target is Target { TargetObject: { } raw } ? Remap(raw, spell.HeldObjectOf(raw)) : Missing(null)));
            }
            if (shell is Spell { Program: { } program } bound && reasons == StackCopyReason.MissingSpellProgram
                && program.Restore(bound, services))
                reasons = StackCopyReason.None;
            if (reasons != StackCopyReason.None) log.Add(new(ordinal, id, kind, reasons));

            object Missing(Guid? stackId)
            {
                reasons |= StackCopyReason.UnmappedOperand;
                return new UnmappedStackOperand(stackId);
            }

            object Remap(object raw, ObjectRef? life) => raw switch
            {
                StackEntry entry => byEntry.TryGetValue(entry.EntryId, out var mapped) && mapped is not null
                    ? new StackEntry(mapped, entry.EntryId) : Missing(entry.EntryId),
                IStackObject onStack => byObject.TryGetValue(onStack, out var mapped) && mapped is not null
                    ? mapped : Missing(onStack.Id),
                Player player => players.TryGetValue(player, out var copy) ? copy : Missing(null),
                ICard card => CopyCard(card, life) is { } copy ? copy : Missing(null),
                UnmappedStackOperand missing => Missing(missing.StackObject),
                _ => Missing(null),
            };
        }
        CopyIssues = log.Finish();

        // CR 400.7, 707.10: an operand can still name a card held in no zone.
        // Reuse the rebinder's own copy when it belongs to one of the selected seats.
        ICard? CopyCard(ICard card, ObjectRef? life) => binder.CopyCard(card, life);

        // The one decision (TriggerProgram.Select) says whether the firing is restored and how.
        TriggeredAbility? RestoreTrigger(TriggeredAbility trigger, Guid entryId) =>
            TriggerProgram.Select(trigger, TriggerSite.StackSupplied) switch
            {
                TriggerCarry.Build => binder.Bind(trigger, entryId),
                TriggerCarry.Rebind when binder.CanRebind(trigger) => (TriggeredAbility)rebinder.Rebind(trigger)!,
                _ => null,
            };
    }

    private static (StackCopyKind Kind, StackCopyReason Reasons) ClassifyCopy(IStackObject original, IStackObject? shell) =>
        original switch
        {
            Spell spell => (StackCopyKind.Spell, StackCopyReason.MissingSpellProgram
                | (shell is null || spell.PermanentCopy?.CreateAbilities is not null
                    ? StackCopyReason.UnmappedOperand : StackCopyReason.None)),
            TriggeredAbility trigger when TriggerProgram.Select(trigger, TriggerSite.StackSupplied) != TriggerCarry.Unsupported =>
                (StackCopyKind.Trigger, shell is null ? StackCopyReason.UnmappedOperand : StackCopyReason.None),
            IActivatedAbility => (StackCopyKind.Activation, StackCopyReason.UnsupportedActivation),
            ITriggeredAbility => (StackCopyKind.Trigger, StackCopyReason.UnsupportedTrigger),
            ISpell => (StackCopyKind.Spell, StackCopyReason.UnsupportedType),
            _ => (StackCopyKind.Other, StackCopyReason.UnsupportedType),
        };

    private static Spell RestoreSpell(Spell original, ICard card, Player controller,
        IReadOnlyDictionary<Player, Player> players, SimRebinder rebinder) =>
        new(card, controller, original.Id, original.Timestamp)
        {
            SourceObject = original.SourceObject,
            // CR 601.2i: the announcement is immutable. Bind only its game-local operands anew.
            Program = original.Program,
            ExileWhenLeavesStack = original.ExileWhenLeavesStack,
            ReturnToHandOnResolution = original.ReturnToHandOnResolution,
            ChosenX = original.ChosenX,
            // The receipt is immutable LKI: its ObjectRefs designate the same incarnations
            // in the destination's object memory and its view contains only values (CR 608.2h).
            PaidObjects = original.PaidObjects,
            CopiedManaValueBasis = original.CopiedManaValueBasis,
            // CR 707.2, 707.10: isolate the per-seat views and the permanent's
            // characteristic functions as we do for a copy on the battlefield.
            CopiedAppearance = (ICardObservation?)rebinder.Rebind(original.CopiedAppearance),
            PermanentCopy = original.PermanentCopy is { CreateAbilities: null } printed
                ? (Effects.CopyEffects.Snapshot?)rebinder.Rebind(printed) : null,
            WasFreeCast = original.WasFreeCast,
            WasCastForEscape = original.WasCastForEscape,
            WasCastFromSuspend = original.WasCastFromSuspend,
            WasCastFromHand = original.WasCastFromHand,
            WasCastFromLibrary = original.WasCastFromLibrary,
            WasCastFromGraveyard = original.WasCastFromGraveyard,
            WasKicked = original.WasKicked,
            CannotBeCountered = original.CannotBeCountered,
            IsCopy = original.IsCopy,
            TimesKicked = original.TimesKicked,
            TotalManaSpentThisCast = original.TotalManaSpentThisCast,
            PostResolutionZoneOverride = original.PostResolutionZoneOverride,
            GiftRecipient = original.GiftRecipient is { } gift && players.TryGetValue(gift, out var recipient)
                ? recipient : null,
        };
}

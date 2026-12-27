using Majik.Core.Abilities;
using ICard = Majik.Core.Cards.ICard;
using Majik.Core.Players;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Spells;
using Majik.Core.Targeting;

namespace Majik.Core.Stack;

/// <summary>
/// The one way a spell or ability is put on the stack, and the one announcement
/// that objects and players become its targets (#5300).
/// <para>CR 601.2c — the objects and players chosen for a spell's targets each
/// become a target of it, and abilities that trigger when they do trigger then.
/// A triggered ability's targets are chosen the same way as it is put on the
/// stack (CR 603.3d), an activated ability's as it is activated (CR 602.2b), and
/// a copy is put on the stack with its targets, kept or chosen anew
/// (CR 707.10, 707.10c). Every object publishes its target choices once through
/// <see cref="Put"/>: ward (CR 702.21a), the "becomes
/// the target of" triggers (CR 603.2e) and valiant read that one
/// <see cref="TargetsChosenEvent"/>, whichever way the object got there.</para>
/// <para>CR 115.7 — a target changed while the object is on the stack becomes
/// a target of it then: <see cref="TargetsChanged"/>. CR 115.10a — only what the
/// object targets is announced, never what it only affects.</para>
/// <para><see cref="Stack.Push"/> is banned everywhere else (the counted ban,
/// <c>BannedApiFunnels.tsv</c>), and <c>BecomesTargetedGuardTests</c> fails on a
/// second maker of the event or a new writer of a stack object's targets.</para>
/// </summary>
internal static class OntoTheStack
{
    /// <summary>
    /// Put <paramref name="stackObject"/> on <paramref name="stack"/> with the
    /// targets it holds: a triggered ability (CR 603.3) or a copy (CR 707.10),
    /// which is announced as nothing else.
    /// </summary>
    internal static StackActivation CopyActivation(Stack stack, StackActivation original, Players.Player controller, IEventBus? events)
    {
        if (!stack.GetAll().Contains(original))
            throw new InvalidOperationException("Only an activated ability on the stack can be copied.");
        return PutActivationCopy(stack, original.CopyOnStack(controller), events);
    }

    /// <summary>CR 707.10c � choose the ability copy's targets before putting it on the stack.</summary>
    internal static async ValueTask<StackActivation> CopyActivationAsync(Stack stack, StackActivation original,
        Players.Player controller, IEventBus? events, Game.GameContext game, Decisions.IDecisions decisions,
        CancellationToken ct = default)
    {
        if (!stack.GetAll().Contains(original))
            throw new InvalidOperationException("Only an activated ability on the stack can be copied.");
        var copy = original.CopyOnStack(controller);
        await new TargetChange(copy, game).ChooseAsync(controller, decisions, isCopy: true, ct).ConfigureAwait(false);
        return PutActivationCopy(stack, copy, events);
    }

    /// <summary>CR 707.10: is this exact firing available to a trigger copier?</summary>
    internal static bool CanCopyTrigger(Stack stack, StackEntry entry, Player controller) =>
        IsLiveEntry(stack, entry, controller) && TryReadTriggerCopy(entry, controller, out _, out _);

    internal static IEnumerable<StackEntry> CopyableTriggerEntries(Stack stack, Player controller)
    {
        if (!CanControlCopy(stack, controller)) yield break;
        foreach (var candidate in stack.TargetableEntries())
            if (candidate is StackEntry entry && TryReadTriggerCopy(entry, controller, out _, out _))
                yield return entry;
    }

    internal static TriggeredAbility? TryCopyTrigger(Stack stack, StackEntry original, Player controller, IEventBus? events)
    {
        var copy = PrepareTriggerCopy(stack, original, controller);
        return copy is null ? null : PutTriggerCopy(stack, copy, events);
    }

    /// <summary>CR 707.10c: if the effect permits new targets, finish choosing before publishing.</summary>
    internal static async ValueTask<TriggeredAbility?> TryCopyTriggerAsync(Stack stack, StackEntry original,
        Player controller, IEventBus? events, Game.GameContext game, Decisions.IDecisions? retarget,
        CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested) return null;
        if (retarget is null) return TryCopyTrigger(stack, original, controller, events);
        if (!ReferenceEquals(game.Stack, stack) || PrepareTriggerCopy(stack, original, controller) is not { } copy)
            return null;

        var boundary = stack.CurrentlyResolving is null ? default : Game.DepartureBoundary.ResolutionChoice;
        try
        {
            var answered = true;
            try
            {
                await new TargetChange(copy, game).ChooseAsync(controller, retarget, isCopy: true, ct,
                    retryAt: boundary).ConfigureAwait(false);
            }
            catch (Decisions.DecisionInterrupted) { answered = false; }

            if (ct.IsCancellationRequested) return null;
            if (boundary != default)
                await TakeUpCopyDepartures(controller, answered, ct).ConfigureAwait(false);
            return answered && !ct.IsCancellationRequested && IsLiveEntry(stack, original, controller)
                ? PutTriggerCopy(stack, copy, events) : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested || controller.HasLost)
        {
            return null;
        }
    }

    private static ValueTask<bool> TakeUpCopyDepartures(Player controller, bool answered, CancellationToken ct) =>
        controller.Game is { } game && game.PendingCheckpoint(Game.DepartureBoundary.ResolutionChoice, answered) is { } point
            ? game.DrainDeparturesAsync(point, ct) : new(false);

    private static bool CanControlCopy(Stack stack, Player controller) =>
        !controller.HasLost && controller.Game is { } game && ReferenceEquals(game.Services.Stack, stack)
        && game.Players.Any(seat => ReferenceEquals(seat, controller));

    private static bool IsLiveEntry(Stack stack, StackEntry entry, Player controller) =>
        CanControlCopy(stack, controller) && !stack.IsResolving(entry) && stack.Contains(entry);

    private static bool TryReadTriggerCopy(StackEntry entry, Player controller, out TriggerOccurrence occurrence, out object? bearer)
    {
        occurrence = default;
        bearer = null;
        return entry.Object is TriggeredAbility { Source: ICard card, Program: { } program } trigger
            && program is not TriggerProgram.ChapterProgram { Chapter.Targets.Count: > 0 }
            && trigger.TryReadCopyOccurrence(entry.EntryId, out occurrence)
            && ReferenceEquals((occurrence.Controller ?? trigger.BuiltFor).Game, controller.Game)
            && (bearer = program.PrepareCardBearer(trigger, card)) is not null;
    }

    private static TriggeredAbility? PrepareTriggerCopy(Stack stack, StackEntry entry, Player controller)
    {
        if (!IsLiveEntry(stack, entry, controller) || !TryReadTriggerCopy(entry, controller, out var occurrence, out var bearer))
            return null;
        var trigger = (TriggeredAbility)entry.Object;
        return trigger.Program!.Materialize(bearer!, controller, occurrence with
        {
            Identity = TriggeredAbility.FreshIdentity(trigger.Source),
            EntryId = null,
            Controller = controller,
            History = Layers.DurationHistory.ForCopy(occurrence.History, trigger.Source,
                (occurrence.Controller ?? trigger.BuiltFor).Id, controller.Id),
            Targets = occurrence.Targets is { Slots.Count: > 0 } held
                ? new HeldTargets(held.Slots.Select(slot => (IReadOnlyList<HeldTarget>)slot.ToArray()).ToArray())
                : null,
            Mode = occurrence.Mode is { Trace: { } trace } mode
                ? mode with { Trace = trace with { Modes = trace.Modes.ToArray() } } : occurrence.Mode,
            Division = occurrence.Division?.ToArray(),
            CopiedAbilityId = trigger.ResolutionAbilityId,
        });
    }

    private static TriggeredAbility PutTriggerCopy(Stack stack, TriggeredAbility copy, IEventBus? events)
    {
        // CR 400.7, 707.10c: a kept target that left does not become a target again.
        var slots = copy.HeldTargetsForChange.Slots;
        HashSet<IStackObject>? onStack = null;
        Put(stack, copy, events, targetsForAnnouncement: slots.Count == 0
            ? [] : slots.SelectMany(slot => slot).Select(target => target.Current).OfType<object>().Where(IsPresent).ToArray());
        return copy;

        bool IsPresent(object target) => target switch
        {
            Player { HasLost: true } => false,
            IStackObject item => (onStack ??= stack.TargetableOnStack().SelectMany(candidate =>
                candidate is StackEntry entry ? new[] { candidate, entry.Object } : [candidate]).ToHashSet()).Contains(item),
            _ => true,
        };
    }

    internal static TriggeredAbility CopyTriggeredMode(Stack stack, StackEntry original, Player controller, IEventBus? events) =>
        RequireTriggerCopy(TryCopyTrigger(stack, original, controller, events));

    internal static async ValueTask<TriggeredAbility> CopyTriggeredModeAsync(Stack stack, StackEntry original,
        Player controller, IEventBus? events, Game.GameContext game, Decisions.IDecisions? retarget, CancellationToken ct = default) =>
        RequireTriggerCopy(await TryCopyTriggerAsync(stack, original, controller, events, game, retarget, ct).ConfigureAwait(false));

    internal static ValueTask<TriggeredAbility> CopyReflexiveAsync(Stack stack, StackEntry original, Player controller,
        IEventBus? events, Game.GameContext game, Decisions.IDecisions? retarget, CancellationToken ct = default) =>
        original.Object is TriggeredAbility { IsReflexive: true }
            ? CopyTriggeredModeAsync(stack, original, controller, events, game, retarget, ct)
            : throw new InvalidOperationException("Only a typed reflexive trigger can be copied here.");

    internal static DelayedTriggeredAbility CopyDelayed(Stack stack, StackEntry original, Player controller, IEventBus? events) =>
        original.Object is DelayedTriggeredAbility
            ? (DelayedTriggeredAbility)CopyTriggeredMode(stack, original, controller, events)
            : throw new InvalidOperationException("Only a typed delayed trigger can be copied here.");

    private static TriggeredAbility RequireTriggerCopy(TriggeredAbility? copy) =>
        copy ?? throw new InvalidOperationException("This trigger entry is unavailable to copy.");

    // CR 707.10: each copy is announced once as a copied spell, without a cast.
    internal static void PutSpellCopy(Stack stack, Spell copy, IStackObject original, IEventBus? events) =>
        Put(stack, copy, events, copy.CurrentHeldTargets(),
            events is null ? null : new SpellCopiedEvent(copy) { Original = StackEntry.Unwrap(original) as ISpell });

    private static StackActivation PutActivationCopy(Stack stack, StackActivation copy, IEventBus? events)
    {
        Put(stack, copy, events, copy.ChosenTargets.Count > 0 ? copy.CurrentHeldTargets() : null);
        return copy;
    }

    /// <summary>CR 115.7 — redirect a position of an activation already on the stack.</summary>
    internal static bool TryRedirectActivation(Stack stack, StackActivation activation, IEventBus? events,
        Game.GameContext game, int slot, int index, object newTarget)
    {
        var entry = stack.GetAll().Zip(stack.GetEntryIds()).LastOrDefault(pair => ReferenceEquals(pair.First, activation));
        if (entry.First is null) return false;
        var change = new TargetChange(activation, game);
        return change.TryReplace(change.Position(slot, index), newTarget, events, entry.Second);
    }

    internal static void Put(Stack stack, IStackObject stackObject, IEventBus? events) =>
        Put(stack, stackObject, events, targetsForAnnouncement: null);

    private static void Put(Stack stack, IStackObject stackObject, IEventBus? events,
        IReadOnlyList<object>? targetsForAnnouncement, SpellCopiedEvent? asCopied = null)
    {
        ArgumentNullException.ThrowIfNull(stack);
        ArgumentNullException.ThrowIfNull(stackObject);
        var entryId = stack.Push(stackObject, default);
        if (asCopied is not null) events?.Publish(asCopied);
        Announce(events, stackObject, targetsForAnnouncement ?? TargetsOf(stackObject), entryId);
    }

    /// <summary>
    /// <see cref="Put(Stack, IStackObject, IEventBus?)"/> for an object whose
    /// putting there is announced as <paramref name="asItIsPut"/> (a spell
    /// becoming cast, CR 601.2i; an ability becoming activated, CR 602.2b),
    /// published before its targets, as clients read them. Generic so the bus
    /// dispatches on the event's own type.
    /// </summary>
    internal static void Put<TEvent>(Stack stack, IStackObject stackObject, IEventBus? events, TEvent asItIsPut,
        TargetsChosenEvent? announcedTargets, LibraryTopProposalVisibility.Scope libraryTopSight)
        where TEvent : GameEvent
    {
        ArgumentNullException.ThrowIfNull(stack);
        ArgumentNullException.ThrowIfNull(stackObject);
        ArgumentNullException.ThrowIfNull(asItIsPut);
        var entryId = stack.Push(stackObject, libraryTopSight);
        events?.Publish(asItIsPut);
        if (events is null) return;

        var committed = announcedTargets ?? Announcement(stackObject.Controller, (stackObject as ISpell)?.Card, TargetsOf(stackObject));
        if (committed is null) return;
        // A registration acquired during payment did not see the earlier target choice.
        committed.MatchedBy ??= stackObject.Controller.Game?.Services.Triggers;
        committed.Commit(stackObject, entryId);
        events.Publish(committed);
    }

    /// <summary>CR 601.2c, 602.2b, 603.2e. Match before any costs are paid. A proposal
    /// that reverses discards this private occurrence (CR 734.1).</summary>
    internal static TargetsChosenEvent? CaptureTargets(Player controller, ICard? spell, IReadOnlyList<IReadOnlyList<object>> targets)
    {
        if (targets.Count == 0 || controller.Game?.Services.Triggers is not { HasTargetingListeners: true } triggers)
            return null;

        var chosen = Announcement(controller, spell, targets.SelectMany(slot => slot));
        if (chosen is not null) triggers.CaptureTargeting(chosen);
        return chosen;
    }

    /// <summary>
    /// CR 115.7 — <paramref name="newTargets"/> became targets of
    /// <paramref name="stackObject"/>, which is already on the stack (a
    /// redirect). Only the new targets become targeted; the kept ones did when
    /// it was put there.
    /// </summary>
    internal static void TargetsChanged(IEventBus? events, IStackObject stackObject, IEnumerable<object> newTargets, Guid? entryId = null)
    {
        ArgumentNullException.ThrowIfNull(stackObject);
        ArgumentNullException.ThrowIfNull(newTargets);
        Announce(events, stackObject, newTargets.ToList(), entryId);
    }

    /// <summary>
    /// The targets <paramref name="stackObject"/> holds, in announcement order:
    /// a spell's per slot (CR 601.2c), an ability's per requirement
    /// (CR 602.2b, 603.3d). An activated ability built with its targets only as
    /// <see cref="ITarget"/>s announces those.
    /// </summary>
    internal static IReadOnlyList<object> TargetsOf(IStackObject stackObject) => stackObject switch
    {
        Spell spell => spell.ChosenTargets.ToList(),
        TriggeredAbility triggered => triggered.ChosenTargets.SelectMany(s => s).ToList(),
        ActivatedAbility { ChosenTargets.Count: > 0 } activated => activated.ChosenTargets.SelectMany(s => s).ToList(),
        ActivatedAbility activated => activated.Targets.OfType<Target>().Select(t => t.TargetObject).OfType<object>().ToList(),
        _ => Array.Empty<object>(),
    };

    // CR 601.2c — nothing becomes the target of an object that targets nothing.
    private static void Announce(IEventBus? events, IStackObject stackObject, IReadOnlyList<object> targets, Guid? entryId = null)
    {
        if (events is null || targets.Count == 0) return;
        var chosen = Announcement(stackObject.Controller, (stackObject as ISpell)?.Card, targets);
        if (chosen is null) return;
        chosen.Commit(stackObject, entryId);
        events.Publish(chosen);
    }

    private static TargetsChosenEvent? Announcement(Player controller, ICard? spell, IEnumerable<object> targets)
    {
        var wrapped = targets.Select(Target.Wrap).OfType<ITarget>().ToList();
        return wrapped.Count == 0 ? null : new TargetsChosenEvent(controller, spell, wrapped);
    }
}

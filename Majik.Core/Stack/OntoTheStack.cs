using Majik.Core.Abilities;
using ICard = Majik.Core.Cards.ICard;
using Majik.Core.Players;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Rules;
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

    /// <summary>CR 700.2g, 707.10: copy the mode and targets of this exact trigger entry.</summary>
    internal static TriggeredAbility CopyTriggeredMode(Stack stack, StackEntry original, Player controller, IEventBus? events) =>
        PutTriggeredModeCopy(stack, PrepareTriggeredModeCopy(stack, original, controller), events);

    /// <summary>CR 707.10c. If permitted, choose new targets for the copy before it is announced.</summary>
    internal static async ValueTask<TriggeredAbility> CopyTriggeredModeAsync(Stack stack, StackEntry original,
        Player controller, IEventBus? events, Game.GameContext game, Decisions.IDecisions? retarget,
        CancellationToken ct = default)
    {
        var copy = PrepareTriggeredModeCopy(stack, original, controller);
        if (retarget is not null)
            await new TargetChange(copy, game).ChooseAsync(controller, retarget, isCopy: true, ct).ConfigureAwait(false);
        return PutTriggeredModeCopy(stack, copy, events);
    }

    private static TriggeredAbility PrepareTriggeredModeCopy(Stack stack, StackEntry original, Player controller)
    {
        ArgumentNullException.ThrowIfNull(stack);
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(controller);
        if (original.Object is not TriggeredAbility trigger || !stack.Contains(original))
            throw new InvalidOperationException("Only a triggered ability entry on the stack can be copied.");
        return trigger.CopyAnnouncedOnStack(original.EntryId, controller);
    }

    private static TriggeredAbility PutTriggeredModeCopy(Stack stack, TriggeredAbility copy, IEventBus? events)
    {
        // CR 400.7, 707.10c. A kept target that left does not become a target again.
        var slots = copy.HeldTargetsForChange.Slots;
        Put(stack, copy, events, targetsForAnnouncement: slots.Count == 0
            ? [] : slots.SelectMany(slot => slot).Select(target => target.Current).OfType<object>().ToArray());
        return copy;
    }

    /// <summary>CR 707.10c. Copy a typed reflexive trigger, keeping or changing its targets before announcement.</summary>
    internal static async ValueTask<TriggeredAbility> CopyReflexiveAsync(Stack stack, StackEntry original, Player controller,
        IEventBus? events, Game.GameContext game, Decisions.IDecisions? retarget, CancellationToken ct = default)
    {
        if (original.Object is not TriggeredAbility trigger || !stack.Contains(original))
            throw new InvalidOperationException("Only a triggered ability entry on the stack can be copied.");
        var copy = trigger.CopyReflexiveOnStack(original.EntryId, controller);
        if (retarget is not null)
            await new TargetChange(copy, game).ChooseAsync(controller, retarget, isCopy: true, ct).ConfigureAwait(false);
        Put(stack, copy, events);
        return copy;
    }

    /// <summary>CR 707.10: copy the delayed firing as its own stack entry.</summary>
    internal static DelayedTriggeredAbility CopyDelayed(Stack stack, StackEntry original, Player controller, IEventBus? events)
    {
        if (original.Object is not DelayedTriggeredAbility trigger || !stack.Contains(original))
            throw new InvalidOperationException("Only a delayed triggered ability entry on the stack can be copied.");
        var copy = trigger.CopyDelayedOnStack(original.EntryId, controller);
        PutTriggeredModeCopy(stack, copy, events);
        return copy;
    }

    // CR 707.10 — each copy is announced once as a copied spell, and never as a cast one.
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

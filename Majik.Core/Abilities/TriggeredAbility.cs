using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.ValueObjects;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Abilities;

/// <summary>
/// Represents a triggered ability on the stack.
/// </summary>
public class TriggeredAbility : ITriggeredAbility, IHoldsObjects
{
    private static readonly IReadOnlySet<ZoneType> DefaultActiveZones =
        System.Collections.Immutable.ImmutableHashSet.Create(ZoneType.Battlefield);

    private ResolutionState _resolutionState;
    private readonly List<ITarget> _targets = new();
    private readonly List<IEffect> _effects = new();

    // Deferred targeting (Rule 601.2c / Rule 603.3): target requests are
    // declared at construction time; chosen targets are stored after the
    // controller's agent responds at stack-entry time, each as the object it
    // is then (CR 400.7, HeldTarget).
    private HeldTargets _held = HeldTargets.None;

    // Deferred mode choice (CR 700.2d / CR 603.3): a modal trigger declares a
    // ModeRequest at construction time; the chosen mode index(es) are stored
    // after the controller's agent responds at stack-entry time (the
    // triggered-ability analogue of ChosenTargets / the activated-ability
    // ChosenX ledger). Null until the engine prompts; effects read it off the
    // resolution context (ResolutionContext.ChosenModes).
    private IReadOnlyList<int>? _chosenModes;

    // CR 601.2d / CR 119.4 — deferred divide-damage announcement for a
    // "deals N damage divided as you choose among …" TRIGGERED ability
    // (Inferno Titan's enters-or-attacks trigger, Fury's ETB). The spec is
    // declared at construction time (the triggered-ability analogue of the
    // spell path's SpellDefinition.DamageDivision); the chosen per-target
    // split is recorded after the controller's agent responds at stack-entry
    // time (Rule 603.3, right after ChosenTargets), then threaded into
    // ResolutionContext.DamageDivision at resolve time. Null until prompted
    // (or when the trigger deals no divided damage).
    private IReadOnlyList<Game.DamageAllocation>? _chosenDamageDivision;

    public Guid Id { get; private set; }

    /// <summary>The keyword ability whose trigger this is (CR 702.108 Prowess,
    /// 702.93 Undying, 702.74 Evoke), set by the keyword's builder, so the
    /// keyword binder never wires it twice (#3839). Null for other triggers.</summary>
    public string? KeywordName { get; set; }
    internal int? KeywordValue { get; init; }

    /// <summary>CR 603.2 — the printed line of an ability that says "This
    /// ability triggers only once each turn" (or "twice"), else null. It is the
    /// key under which the source's object counts its firings
    /// (<see cref="TriggerManager"/>): counted as it triggers, so a countered
    /// one is used, and not when an intervening "if" or a suppression keeps it
    /// from triggering. A new object has used none (CR 400.7), a copy keeps its
    /// own count (CR 707.2). The line contains only printed text.</summary>
    public string? OnceEachTurnLine
    {
        get => _onceEachTurnLine;
        init => (_onceEachTurnLine, _turnUseKey) = (value, "triggered:" + value);
    }

    private readonly string? _onceEachTurnLine;
    private readonly AbilityUseKey? _turnUseKey;

    /// <summary>How often a turn an ability with <see cref="OnceEachTurnLine"/>
    /// triggers.</summary>
    public int TimesEachTurn { get; init; } = 1;

    // Built with the line: asked at every match, so it allocates nothing there.
    internal AbilityUseKey TurnUseKey => _turnUseKey!;

    /// <summary>
    /// CR 603.3a — the controller of a triggered ability is the player who
    /// controlled its source when it triggered. For an ability of a permanent
    /// on the battlefield that is the permanent's controller at that moment
    /// (CR 108.4, 110.2: a stolen permanent's abilities are the thief's),
    /// stamped as it triggers and kept per firing like the source stamps
    /// (#4225); for an ability that looks back at its source leaving, the
    /// player who controlled it as it left (CR 603.10a, #5204). Before it
    /// triggers, and for a delayed trigger (CR 603.7d) or a source off the
    /// battlefield otherwise, the player it was built for. A copy uses the player
    /// under whose control it was put on the stack (CR 707.10).
    /// </summary>
    public Player Controller => _readingSource is { } reading
        ? reading.Controller ?? _builtFor
        : ControllerWhenTriggered ?? ControllerNow() ?? _builtFor;

    private readonly Player _builtFor;

    /// <summary>#4225 — the source's controller when the current firing
    /// triggered (CR 603.3a). Null before the ability triggers, once the
    /// firing has resolved, and for an ability whose controller is fixed
    /// (<see cref="SourceController"/> gives none).</summary>
    public Player? ControllerWhenTriggered { get; private set; }

    /// <summary>
    /// #4225 — "you" for this ability right now: the controller of its source
    /// permanent while that permanent is on the battlefield (CR 108.4, 110.2),
    /// otherwise null. A delayed triggered ability is controlled by the player
    /// who controlled what created it (CR 603.7d), so it has none.
    /// </summary>
    public Player? SourceController() =>
        this is not DelayedTriggeredAbility
        && Source is Permanent { IsPresentOnBattlefield: true, Controller: { } c } ? c : null;
    /// <summary>CR 603.3a, 109.4. "You" at trigger time: the controller in the
    /// game state the condition reads. A card in a graveyard has only an owner.</summary>
    internal Player? ControllerNow() => _readingSource?.Controller
        ?? SourceController()
        ?? SpellController()
        ?? (this is not DelayedTriggeredAbility && Condition.ZoneTiming == ZoneTriggerTiming.Arrival
            && Source is ICard { Zone: ZoneType.Graveyard } arrived ? arrived.Owner : null);

    // CR 112.2, 603.3a: the player who cast a spell controls its own cast triggers, whoever owns the card.
    private Player? SpellController() =>
        this is not DelayedTriggeredAbility && Source is ICard { Zone: ZoneType.Stack } card
            ? _builtFor.Game?.Services.Stack.ControllerOfCast(card) : null;

    private TriggerSourceAtMove? _readingSource;

    // CR 707.7: the copy effect that supplied this set of linked abilities.
    internal Layers.Timestamp CopyEffect { get; set; }
    internal int? CopiedFlipFace { get; set; }

    // CR 113.7a — this identity travels with the firing even after its grant is gone.
    internal bool GrantedByConditionalSelfGrant { get; set; }

    /// <summary>An effect gave this ability to its bearer (CR 613.1f), which does not print it.</summary>
    internal bool IsGranted { get; set; }

    // CR 603.3. An explicit stack snapshot can restore this firing with its source and controller.
    internal bool RebindStackEntry { get; init; }

    /// <summary>Where this ability's behaviour came from, as data, for a copy of the game to build
    /// again (#6048, <see cref="Simulation.TriggerProgram"/>). Set by the builder that makes the
    /// ability, and kept by every firing and copy of it. Null for an ability no program restores.</summary>
    internal Simulation.TriggerProgram? Program { get; set; }

    /// <summary>The player this ability was built for, before it triggers (CR 603.3a).</summary>
    internal Player BuiltFor => _builtFor;

    /// <summary>The ability this is a firing of (#4130): the one registered with the game, or
    /// itself when it is that.</summary>
    internal TriggeredAbility RegisteredOriginal => _firingOf ?? this;

    /// <summary>Whether this firing was restored into a copy of the game by its program (#6048).</summary>
    internal bool IsRestoredOccurrence { get; private set; }

    /// <summary>
    /// Whether the program is the whole of this ability: it holds no mode, division, "may", limit,
    /// intervening "if" or face gate of its own, and no target, choice or mode beyond the ones the
    /// program builds (CR 603.3c, 603.3d, 603.4, 603.5). A program that is more than that is restored
    /// when its builder is known to bind each of them, not before. The targets a program builds are
    /// chosen as the firing goes on the stack, so a firing waiting holds none and a stacked one holds
    /// one list for each requirement (CR 603.3d, 115.1); the binder maps them.
    /// </summary>
    internal bool CarriesOnlyItsProgram =>
        Program is { } program
        && (program switch
        {
            Simulation.TriggerProgram.RepeatingProgram => this is RepeatingDelayedTriggeredAbility,
            Simulation.TriggerProgram.DelayedProgram => GetType() == typeof(DelayedTriggeredAbility),
            _ => GetType() == typeof(TriggeredAbility),
        })
        && (ModeRequest is null ? _chosenModes is null && ModalPlay is null : HasTypedMode)
        && DamageDivision == program.FiringFrame?.DamageDivision
        && (DamageDivision is not null || _chosenDamageDivision is null)
        && OptionalPrompt == program.Optional && (OnceEachTurnLine is not null) == (program.FiringFrame?.OnceEachTurn == true)
        && RoomDoorOrdinal is null && IsReflexive == program.IsReflexive
        && TargetRequests.Count == program.Targets && _targets.Count == 0
        && (_held.Slots.Count == 0 || _held.Slots.Count == program.Targets || HasTypedMode || TargetSeats is not null)
        && ActiveWhen is null && _targetRequestsFor is null
        && (_interveningIfFor is not null) == program.HasInterveningIf
        && (InterveningIf is not null) == program.HasInterveningIf;

    public DateTime Timestamp { get; private set; }
    internal int? ReplayTriggerSlot { get; private set; }

    /// <summary>The slot's number in a copy of a game that renames its identities
    /// (<see cref="Simulation.SeatCanonicalForm"/>).</summary>
    internal void RenumberReplaySlot(int slot) => ReplayTriggerSlot = slot;
    public object Source { get; }

    /// <summary>The typed frame of a defined trigger; null for one built by hand.</summary>
    public Definitions.TriggeredAbilityDef? Definition => (Program as Simulation.TriggerProgram.FrameProgram)?.Frame;

    /// <summary>The instruction of a defined trigger; null for one built by hand.</summary>
    public Definitions.EffectDef? DefinedEffect => Definition?.Effect;

    /// <summary>The count this ability makes of what the player its event names controls (CR 608.2h, 800.4i).</summary>
    internal Definitions.QuantityDef.ControlledByNamedPlayer? NamedPlayerCount =>
        (DefinedEffect as Definitions.EffectDef.PutCountedCounters)?.Count as Definitions.QuantityDef.ControlledByNamedPlayer
        ?? (DefinedEffect is { } effect ? CardText.Families.PredefinedTokensRow.HitArtifactCount(effect) : null);

    /// <summary><see cref="DefinedEffect"/> of a trigger that fires as its own source enters and is not a "may"
    /// (CR 603.6a, 603.5): what casting the permanent commits its controller to.</summary>
    public Definitions.EffectDef? MandatoryEntryEffect => Program is Simulation.TriggerProgram.FrameProgram
    {
        Frame:
        {
            Optional: false,
            When: Definitions.TriggerDef.EntersSelf or Definitions.TriggerDef.EntersOrDiesSelf
                or Definitions.TriggerDef.EntersOrAttacksSelf or Definitions.TriggerDef.EntersOrWatched
                or Definitions.TriggerDef.ObjectEnters { OrSelf: true },
        } frame,
    } ? frame.Effect : null;
    public IReadOnlyList<ITarget> Targets => _targets.AsReadOnly();
    public IReadOnlyList<IEffect> Effects => _effects.AsReadOnly();
    public bool IsResolving => _resolutionState.IsResolving;
    public ITriggerCondition Condition { get; }
    public Func<bool>? InterveningIf { get; private set; }

    // CR 603.4 — an intervening "if" that asks about its own firing.
    private readonly Func<TriggeredAbility, bool>? _interveningIfFor;

    // CR 603.3d — target requirements that depend on what the firing's event
    // named ("target planeswalker that player controls").
    private readonly Func<TriggeredAbility, IReadOnlyList<TargetRequest>>? _targetRequestsFor;

    public IReadOnlySet<ZoneType> ActiveZones { get; }

    /// <summary>
    /// CR 711.3 — a face/state predicate gating whether this trigger's ABILITY
    /// is currently present on the object. Distinct from
    /// <see cref="InterveningIf"/> (which is a CR 603.4 condition re-checked at
    /// trigger time AND on resolution for an ALREADY-present ability): a false
    /// <see cref="ActiveWhen"/> means the ability isn't on the object at all —
    /// it can't trigger. Used by transform DFCs to attach BOTH faces' triggered
    /// abilities while only the active face's set fires (no register/unregister
    /// churn across the day/night flip). Null ⇒ always active.
    /// </summary>
    public Func<bool>? ActiveWhen { get; }

    internal int? RoomDoorOrdinal { get; init; }

    /// <summary>True iff this trigger's ability is currently present on its
    /// object (its <see cref="ActiveWhen"/> face/state gate passes, or there is
    /// no gate). Reads the live face state each call — no caching.</summary>
    public bool IsActiveFace() => (ActiveWhen?.Invoke() ?? true)
        && (Source is not Card card || card.IsOnUpFace(this));

    /// <summary>
    /// Targeting requests that the controller's agent must satisfy when the
    /// ability is about to be placed on the stack (Rule 603.3).
    /// Empty when the ability needs no targets.
    /// </summary>
    public IReadOnlyList<TargetRequest> TargetRequests { get; private set; }

    /// <summary>
    /// The targets chosen by the controller's agent (parallel list-of-lists
    /// matching <see cref="TargetRequests"/>). Populated by
    /// <see cref="SetChosenTargets"/> before the ability is pushed onto the
    /// stack. Effects should read from here, not from the legacy
    /// <see cref="Targets"/> collection.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<object>> ChosenTargets
    {
        get
        {
            // #4130 — a resolving trigger reads only its own targets (CR 608.2b).
            if (Resolving.Value is { } scope && !ReferenceEquals(scope.Ability, this)
                && !ReferenceEquals(scope.Ability._firingOf, this) && !scope.SeatIsAnswering)
                CrossTargetReads.Add($"{NameOf(scope.Ability.Source)} read {NameOf(Source)}'s targets");
            return TargetSeats?.Combine(_held.Chosen) ?? _held.Chosen;
        }
    }

    /// <summary>
    /// #4130 — the triggered ability resolving on this async flow, so a read of
    /// another ability's <see cref="ChosenTargets"/> during resolution is seen.
    /// </summary>
    private static readonly AsyncLocal<TargetReadScope?> Resolving = new();

    // The same scope flows through both sides of the channel's await. A counter
    // keeps overlapping questions from resuming the probe too early.
    internal static void SeatStartedAnswering()
    {
        if (Resolving.Value is { } scope) Interlocked.Increment(ref scope.AnswersInProgress);
    }

    internal static void SeatFinishedAnswering()
    {
        if (Resolving.Value is { } scope) Interlocked.Decrement(ref scope.AnswersInProgress);
    }

    private sealed class TargetReadScope(TriggeredAbility ability)
    {
        internal int AnswersInProgress;
        internal TriggeredAbility Ability { get; } = ability;
        internal bool SeatIsAnswering => Volatile.Read(ref AnswersInProgress) != 0;
    }

    /// <summary>
    /// #4130 — every read by a resolving trigger's effect of a different
    /// ability's chosen targets ("&lt;resolving source&gt; read &lt;source&gt;'s
    /// targets"). A resolve body must use its own targets (its
    /// <see cref="ResolutionContext.ChosenTargets"/>): another ability's are
    /// stale or belong to a different object on the stack. The full-game gate
    /// asserts this stays empty.
    /// </summary>
    public static System.Collections.Concurrent.ConcurrentBag<string> CrossTargetReads { get; } = new();

    private static string NameOf(object source) => source is Cards.ICard c ? c.Name : source.GetType().Name;

    /// <summary>
    /// CR 700.2d / CR 601.2b — the "choose one (or more)" mode request this
    /// trigger carries, declared at construction time. Null for a non-modal
    /// trigger. When present, the engine prompts the controller's agent for the
    /// mode(s) at stack-entry time (Rule 603.3) and records the answer via
    /// <see cref="SetChosenModes"/> — the triggered-ability analogue of
    /// <see cref="TargetRequests"/> / the activated-ability
    /// <c>ChosenX</c> ledger.
    /// </summary>
    public ModeRequest? ModeRequest { get; }

    /// <summary>
    /// CR 603.5 / CR 117.x — the "you may" gate this trigger carries, declared
    /// at construction time. Null for a MANDATORY trigger ("whenever X, do Y").
    /// When present, the trigger is OPTIONAL ("whenever X, you may do Y"): at
    /// resolution (CR 603.5 — the choice to perform a "may" instruction is made
    /// as the ability resolves) the controller's agent is prompted yes/no via
    /// <see cref="IPlayerAgent.ChooseYesNoAsync(string,Cards.BotIntent,System.Threading.CancellationToken)"/>;
    /// on a NO the effects are skipped entirely (the ability resolves as a
    /// no-op). When no agent is available to prompt (the dispatcher / shape
    /// path) the action is auto-taken — behaviour-preserving for every "you may"
    /// trigger written before this gate shipped, all of which resolved
    /// mandatorily. The triggered-ability analogue of the binder-bound optional
    /// yes/no prompt (#2720) but for bespoke-factory triggers.
    /// </summary>
    public OptionalTriggerPrompt? OptionalPrompt { get; private set; }

    /// <summary>#4141 — make this trigger a "you may" (CR 603.5) when its
    /// factory did not: <see cref="Majik.Core.CardData.OptionalTriggerBinder"/>.
    /// A prompt the factory declared is kept.</summary>
    internal void MakeOptional(OptionalTriggerPrompt prompt)
    {
        if (OptionalPrompt is not null) return;
        OptionalPrompt = prompt;
        // A line of text that asks is still that line: a copy of the game builds it again with the question (#6048,
        // CR 603.5). Any other program is no longer the whole of the ability, which the question makes more than it.
        if (Program is Simulation.TriggerProgram.TextProgram text) Program = text with { Prompt = prompt };
    }

    /// <summary>
    /// CR 603.12 — a reflexive trigger, fired by an action taken while another
    /// ability resolved (<see cref="ReflexiveTrigger"/>). It is removed rather
    /// than put on the stack when it needs a target and none can be chosen
    /// (CR 603.3d).
    /// </summary>
    public bool IsReflexive { get; init; }

    /// <summary>
    /// The mode indexes for the firing being announced or resolved (CR 603.3c, 700.2b).
    /// <see cref="SetChosenModes"/> records the answer before the push. While a typed firing
    /// is stacked, <see cref="ModeOfEntry"/> reads its entry's choice. After the pop,
    /// <see cref="ResolutionContext.ChosenModes"/> carries it to the effect.
    /// </summary>
    public IReadOnlyList<int>? ChosenModes => _chosenModes;
    // Ordinary abilities and legacy modal abilities keep the original trace slot. A typed firing
    // records its announcement when it goes on the stack (CR 603.3c).
    private IModalResolutionState? _modalState;

    internal ModalResolution? ModalPlay
    {
        get => _modalState?.Trace;
        set
        {
            if (_modalState is ModalStackState state) state.Trace = value;
            else if (_modalState is PendingModeHistory pending) pending.Trace = value;
            else _modalState = value;
        }
    }

    internal bool HasTypedMode => ModeRequest is not null
        && Program is Simulation.TriggerProgram.FrameProgram { Frame.Effect: Definitions.EffectDef.Modal };

    internal bool HasModeTurnHistory => Program is Simulation.TriggerProgram.ModeHistoryFrameProgram;

    // CR 400.7, 113.7a: waiting siblings share the source incarnation's history even after it leaves.
    internal ObjectState? ModeTurnLedger => (_modalState as PendingModeHistory)?.Ledger;

    internal void HoldModeTurnLedger(ObjectState ledger) => _modalState = new PendingModeHistory(ledger);

    // CR 734.1: a reversed payment restores the state of the same object (CR 400.7).
    internal void RestoreModeTurnLedgerAfterReversal()
    {
        if (_modalState is PendingModeHistory pending && Source is Card card && SourceObject == card.Ref)
            pending.Ledger = card.TurnLedger;
    }

    private sealed class PendingModeHistory(ObjectState ledger) : IModalResolutionState
    {
        internal ObjectState Ledger { get; set; } = ledger;
        internal int? AnnouncementTurn { get; set; }
        public ModalResolution? Trace { get; set; }
    }

    internal void ApplyModeTurnHistory(string?[] reasons, int turn)
    {
        if (ModeTurnLedger is not { } ledger || Program is not Simulation.TriggerProgram.ModeHistoryFrameProgram program)
            return;
        for (var mode = 0; mode < program.ModeKeys.Length; mode++)
            if (ledger.TimesUsedOnTurn(program.ModeKeys[mode], turn) > 0)
                reasons[mode] = "This mode has already been chosen this turn.";
    }

    internal void PrepareModeTurnUse(int turn, CancellationToken ct)
    {
        if (_modalState is not PendingModeHistory pending) return;
        ct.ThrowIfCancellationRequested();
        pending.AnnouncementTurn = turn;
    }

    internal readonly record struct AnnouncedMode(IReadOnlyList<int> Choice, ModalResolution? Trace);

    // CR 603.3, 707.10: keep the firing's event and linked abilities with the announced choice.
    private readonly record struct ModalEntry(Guid Id, AnnouncedMode Mode, TriggerFiring Firing,
        Layers.Timestamp CopyEffect, int? CopiedFlipFace);

    private sealed record CopiedTrigger(ModalResolution? Trace, int? SourceTransforms, Guid AbilityId) : IModalResolutionState;

    private class ModalStackState(ModalEntry entry) : IModalResolutionState
    {
        internal ModalEntry? Entry { get; set; } = entry;
        public ModalResolution? Trace { get; set; }
    }

    private sealed class CopiedModalStackState(ModalEntry entry, CopiedTrigger copy) : ModalStackState(entry)
    {
        internal CopiedTrigger Copy { get; } = copy;
    }

    private CopiedTrigger? CopyState => _modalState switch
    {
        CopiedTrigger copy => copy,
        CopiedModalStackState modal => modal.Copy,
        _ => null,
    };

    internal bool IsStackCopy => CopyState is not null;

    // CR 707.10b: resolution counts use the original ability's lineage; registrations use _firingOf.
    internal Guid ResolutionAbilityId => CopyState?.AbilityId ?? RegisteredOriginal.Id;

    internal bool HasStackedMode => _modalState is ModalStackState;

    private void SaveMode(Guid entryId, AnnouncedMode choice)
    {
        var entry = new ModalEntry(entryId, choice, Firing, CopyEffect, CopiedFlipFace);
        _modalState = CopyState is { } copy ? new CopiedModalStackState(entry, copy) : new ModalStackState(entry);
    }

    private ModalEntry? ModalEntryOf(Guid entryId) =>
        _modalState is ModalStackState { Entry: { } entry } && entry.Id == entryId ? entry : null;

    internal AnnouncedMode? ModeOfEntry(Guid entryId)
    {
        if (!HasTypedMode) return null;
        lock (_firingStamps) return ModalEntryOf(entryId)?.Mode;
    }

    // CR 603.3d. The counted target limits this firing was put on the stack with.
    internal TargetCeilings? AnnouncedTargetCeilings { get; set; }
    internal TargetSeatLayout? TargetSeats { get; set; }
    internal int? DamageDivisionSlot => DamageDivision is { TargetSlotIndex: var slot }
        ? TargetSeats?.PositionOf(slot) ?? slot : null;

    // CR 700.2c. Outside the stack, the firing is announcing, copying or resolving its mode.
    internal IReadOnlyList<TargetRequest?> EffectiveTargetRequests
    {
        get
        {
            IReadOnlyList<TargetRequest?> requests = TargetRequests;
            if (HasTypedMode)
            {
                var choice = _modalState is ModalStackState { Entry: { } entry } ? entry.Mode.Choice : _chosenModes;
                if (choice is not null) requests = RequestsForMode(choice).Requests;
            }
            if (TargetSeats is { } seats) requests = seats.Expand(requests);
            return AnnouncedTargetCeilings?.Apply(requests) ?? requests;
        }
    }

    internal (IReadOnlyList<TargetRequest?> Requests, int? Count) RequestsForMode(IReadOnlyList<int> modes) =>
        ModalTargetLayout.ChosenRequirements(ModeRequest!.Modes.Count, TargetRequests, modes);

    // Check announcement shape without consulting current target legality (CR 400.7, 608.2b).
    internal bool TargetCountsFit(IReadOnlyList<TargetRequest?> requests, bool waiting = false)
    {
        if (TargetSeats is { } seats)
        {
            if (waiting) return false;
            requests = seats.Expand(requests);
        }
        var slots = _held.Slots;
        if (!waiting && AnnouncedTargetCeilings is { } ceilings)
        {
            if (ceilings.Maxima.IsDefault || ceilings.Maxima.Length != requests.Count) return false;
            requests = ceilings.Apply(requests);
        }
        if (slots.Count > requests.Count || !waiting && slots.Count != requests.Count) return false;
        for (var index = 0; index < slots.Count; index++)
        {
            var count = slots[index].Count;
            if (requests[index] is { } request ? count < request.MinTargets || count > request.MaxTargets : count != 0)
                return false;
        }
        return true;
    }

    // CR 707.10: read the exact announcement under the stamp lock. A copy needs a
    // committed entry, including when the stamp names no source incarnation.
    internal bool TryReadCopyOccurrence(Guid entryId, out Simulation.TriggerOccurrence occurrence)
    {
        occurrence = default;
        lock (_firingStamps)
        {
            if (!_entryStamps.TryGetValue(entryId, out var stamp)) return false;
            var modal = ModalEntryOf(entryId);
            if (Simulation.TriggerProgram.Select(this, Simulation.TriggerSite.StackSeated, modal?.Mode) != Simulation.TriggerCarry.Build)
                return false;
            var (source, controller, transforms, history) = stamp;
            occurrence = ReadOccurrence(entryId, source, controller, transforms, history, modal);
            return DivisionFits(occurrence);
        }
    }

    // Allocations are in declaration order, one for each position in the divided slot.
    private bool DivisionFits(Simulation.TriggerOccurrence occurrence)
    {
        if (DamageDivision is not { } spec || DamageDivisionSlot is not { } index) return occurrence.Division is null;
        var slots = _held.Slots;
        if ((uint)index >= (uint)slots.Count) return false;
        var slot = slots[index];
        if (occurrence.Division is not { } division) return slot.Count == 0;
        if (division.Count != slot.Count) return false;
        long total = 0;
        for (var i = 0; i < division.Count; i++)
        {
            if (division[i] is not { Amount: > 0 } share || share.TargetSlotPosition != i
                || !ReferenceEquals(share.Target, slot[i].Chosen))
                return false;
            total += share.Amount;
        }
        return slot.Count == 0 || spec.AnnouncementAmount is not null || total == spec.TotalDamage;
    }

    internal void DiscardModeAnnouncement()
    {
        lock (_firingStamps)
        {
            _firingStamps.TryDequeue(out _);
            if (_modalState is PendingModeHistory) _modalState = null;
            _chosenModes = null;
            ModalPlay = null;
        }
    }

    /// <summary>
    /// CR 601.2d / CR 119.4 — the "deals N damage divided as you choose among
    /// …" announcement this trigger carries, declared at construction time.
    /// Null for a trigger that deals no divided damage. When present, the
    /// engine prompts the controller's agent for the per-target split AFTER
    /// targets are chosen (Rule 603.3, in
    /// <see cref="TriggerManager.PutPendingTriggersOnStackAsync"/>) and records
    /// the answer via <see cref="SetChosenDamageDivision"/> — the
    /// triggered-ability analogue of the spell path's
    /// <see cref="SpellDefinition.DamageDivision"/>
    /// (<see cref="SpellCastFlow.DivideDamageAsync"/>).
    /// </summary>
    public DamageDivisionSpec? DamageDivision { get; }

    /// <summary>
    /// CR 601.2d — the per-target damage split chosen by the controller's agent
    /// for this trigger's <see cref="DamageDivision"/>. Populated by
    /// <see cref="SetChosenDamageDivision"/> before the ability is pushed onto
    /// the stack; threaded into <see cref="ResolutionContext.DamageDivision"/>
    /// at resolve time. Null until the engine prompts (or when the trigger is
    /// non-divided, or a null agent records nothing — the effect body then
    /// falls back to an even split). Each entry pairs a chosen target token
    /// (and its position in the divided slot) with the assigned amount.
    /// </summary>
    public IReadOnlyList<Game.DamageAllocation>? ChosenDamageDivision => _chosenDamageDivision;

    /// <summary>
    /// What this firing's trigger event named, kept per firing
    /// (<see cref="TriggerFiring"/>).
    /// </summary>
    internal TriggerFiring Firing { get; private set; }
    internal bool BeingAnnounced { get; set; }

    /// <summary>
    /// CR 603.3 — "that player": the player this firing's event named, stamped
    /// by the condition as it matches and read at resolution off
    /// <see cref="ResolutionContext.TriggeringPlayer"/>.
    /// </summary>
    public Player? TriggeringPlayer => Firing.Player;

    /// <summary>Stamp the triggering player (<see cref="TriggeringPlayer"/>).</summary>
    public void SetTriggeringPlayer(Player? player) => Firing = Firing with { Player = player };

    internal void BindMonarchChange(MonarchChangedEvent change) =>
        Firing = Firing with { Player = change.NewMonarch, PreviousMonarch = change.PreviousMonarch };

    /// <summary>
    /// CR 603.3 — the "it" / "that creature" the trigger event named, read at
    /// resolution off <see cref="ResolutionContext.TriggeringObject"/>.
    /// </summary>
    public TriggeringObject? TriggeringObject => Firing.Object;

    /// <summary>The objects named together by this firing ("those cards", CR 608.2h).</summary>
    public IReadOnlyList<TriggeringObject> TriggeringObjects => Firing.Objects ?? [];

    internal void SetTriggeringObjects(IReadOnlyList<TriggeringObject> objects) =>
        Firing = Firing with { Objects = objects };

    /// <summary>Stamp the object the trigger event named (CR 603.3), as it
    /// currently is (CR 400.7).</summary>
    public void SetTriggeringObject(Cards.Card card) => SetTriggeringObject(card, card.Ref);

    /// <summary>Stamp an object of <paramref name="card"/> that the trigger event
    /// named and that may be gone already (the permanent that left).</summary>
    public void SetTriggeringObject(Cards.Card card, ObjectRef named) =>
        SetTriggeringObject(new TriggeringObject(card, named));

    internal void SetTriggeringObject(TriggeringObject named) => Firing = Firing with { Object = named };

    internal void SetTriggeringDamageSource(TriggeringObject source) => Firing = Firing with { DamageSource = source };

    /// <summary>
    /// CR 603.2 / 119.9 / 608.2h — the "that much" / "that many" of the trigger
    /// event (the life gained or lost, the damage dealt), read at resolution
    /// off <see cref="ResolutionContext.TriggeringAmount"/>, so two events
    /// while the first firing waits each keep their own amount.
    /// </summary>
    public int? TriggeringAmount => Firing.Amount;

    // CR 202.3, 601.2i. This value belongs to the matching cast. Other amounts in
    // the firing record can describe damage or life changes, and zero is a cast value.
    internal int? TriggeringSpellManaValue => CapturesSpellManaValue && Program?.FiringFrame?.ReadsTriggeringCastKicks != true
        ? Firing.Amount : null;

    private bool CapturesSpellManaValue => Program is Simulation.TriggerProgram.KeywordProgram { Keyword: Keywords.CascadeHelper.Keyword }
        || Program?.FiringFrame is
        {
            When: Definitions.TriggerDef.SpellCast { TargetsAtCast: not Definitions.TriggerDef.SpellCast.AnnouncedTargetTest.OneOrMoreWithCount }
                or Definitions.TriggerDef.SpellCastFromHand,
        };

    // CR 601.2h, 603.4. Fixed as the cast trigger fires, for a frame whose "if" asks it.
    internal bool TreasureManaSpentOnTriggeringSpell => Firing.TreasureManaSpent;

    /// <summary>The publicly committed mana total, when this firing needs it (CR 601.2h, 603.2).</summary>
    public int? TriggeringCastManaSpent => Firing.CastManaSpent;

    private bool ReadsTreasureManaSpent => Program?.FiringFrame is
        { If: Definitions.ConditionDef.TreasureManaSpentOnTriggeringSpell };

    internal bool ReadsTreasureManaOfYourCasts => ReadsTreasureManaSpent
        && Program!.FiringFrame is { When: Definitions.TriggerDef.SpellCast { Who: Definitions.TriggerPlayer.You } };

    /// <summary>Stamp the amount of the trigger event
    /// (<see cref="TriggeringAmount"/>).</summary>
    public void SetTriggeringAmount(int? amount) => Firing = Firing with { Amount = amount };

    /// <summary>CR 508.1b, 802.2a — the attack this firing triggered on
    /// ("whenever a creature attacks"), stamped by <see cref="IsTriggered"/>
    /// for every such ability; null for any other event. Read at resolution off
    /// <see cref="ResolutionContext.TriggeringAttack"/>.</summary>
    public TriggeringAttack? TriggeringAttack => Firing.Attack?.Now(Combat.CombatStatus.Of(Controller));

    /// <summary>
    /// CR 508.5, 802.2a — "defending player" for this firing: that of the attack
    /// it triggered on, else that of its source, the attacking creature the
    /// ability belongs to. A card asks this (or
    /// <see cref="ResolutionContext.DefendingPlayer"/> as it resolves) and keeps
    /// no defending player of its own: there is none for a whole combat.
    /// </summary>
    public Player? DefendingPlayer => TriggeringAttack?.DefendingPlayer
        ?? (SourceObject is { } self ? Combat.CombatStatus.Of(Controller)?.DefendingPlayerOf(self) : null);

    internal TriggerFiring FiringOfEntry(Guid? entryId)
    {
        lock (_firingStamps) return entryId is { } id ? ModalEntryOf(id)?.Firing ?? Firing : Firing;
    }

    internal void ObserveDepartureFact(bool occurred) => RestoreFiring(Firing with { ObservedDepartureFact = occurred });

    internal void RestoreFiring(TriggerFiring firing)
    {
        lock (_firingStamps)
        {
            Firing = firing;
            if (_modalState is ModalStackState { Entry: { } entry } state)
                state.Entry = entry with { Firing = firing };
        }
    }

    /// <summary>CR 603.3 — "that spell": the condition of a cast trigger keeps the
    /// spell its event named (<see cref="ResolutionContext.TriggeringCastSpell"/>).</summary>
    internal void SetTriggeringCastSpell(Spells.ISpell? spell) => Firing = Firing with { CastSpell = spell };

    internal bool ReadsCastSpellPower { get; init; }

    // A departed cast in a fork needs revalidation of its snapshot, even after
    // its actual spell reference has been discarded.
    internal bool NamesStackObject => Firing.TargetingEntry is not null || Firing.CastSpell is not null
        || ReadsCastSpellPower && Firing.Object is not null;

    /// <summary>
    /// CR 603.10a / 113.7a — the object of the source card this firing is about:
    /// for an ability that looks back at its source leaving the battlefield the
    /// permanent that left, otherwise the object the source is as it triggers.
    /// Effects read it through <see cref="ResolutionContext.SourceView"/>, and
    /// an effect that acts for "this permanent" tells that object from a later
    /// one of the same card (flickered in response) with
    /// <see cref="ResolutionContext.SourceIsStillThatPermanent"/> (CR 400.7).
    /// Null when the source is not a card or the ability did not trigger (a
    /// unit test resolving it directly).
    /// <para>CR 603.3 — the engine puts the same ability object on the stack
    /// once per firing, so it is kept per firing: each firing's stamp waits in
    /// order until that firing is put on the stack, is then held for its stack
    /// entry, and is made current again as that entry is popped to resolve. A
    /// flickered source's old firing therefore still names the old object even
    /// after the new object's firing re-stamped the ability.</para>
    /// </summary>
    public ObjectRef? SourceObject { get; private set; }

    /// <summary>Set <see cref="SourceObject"/> for a firing on
    /// <paramref name="e"/> (null for a trigger no event matched), before the
    /// intervening "if" is asked.</summary>
    internal void NameSourceObject(GameEvent? e, TriggerSourceAtMove? source = null)
    {
        if (Source is not Card card)
        {
            SourceObject = null;
            return;
        }

        // CR 603.7 — a delayed ability is about the object that made it,
        // whatever its card has become since.
        if (SourceObjectWhenCreated is { } created)
        {
            SourceObject = created;
            return;
        }

        SourceObject = source?.Object ?? LookedBackAtDeparture(e, card)?.ObjectThatLeft ?? card.Ref;
    }

    internal void RestoreSourceObject(ObjectRef? value) => SourceObject = value;

    /// <summary>As <see cref="ResolutionContext.SourceView"/>, for the
    /// intervening "if", which is asked outside a resolution.</summary>
    internal IObjectView SourceView(Card card) => ObjectViews.Of(card, SourceObject);

    // Not readonly: each firing copy (NewFiring) gets its own (#4130).
    private Queue<(ObjectRef? Object, Player? Controller, Layers.DurationHistory? History)> _firingStamps = new();
    private Dictionary<Guid, (ObjectRef? Object, Player? Controller, int? Transforms, Layers.DurationHistory? History)> _entryStamps = new();
    private int? _sourceTransformCount;
    private Layers.DurationHistory? _sourceHistory;

    // The objects this ability and its firings waiting for the stack, or on it,
    // refer to.
    IEnumerable<ObjectRef> IHoldsObjects.HeldObjects
    {
        get
        {
            var held = new List<ObjectRef>();
            if (SourceObject is { } current) held.Add(current);
            if (TriggeringObject is { } named) held.Add(named.Object);
            if (Firing.DamageSource is { } dealer) held.Add(dealer.Object);
            foreach (var item in TriggeringObjects) held.Add(item.Object);
            if (Firing.Attack?.AttackedObject is { } attacked) held.Add(attacked);
            if (!ReadsCastSpellPower && Firing.CastSpell is IHoldsObjects spell) held.AddRange(spell.HeldObjects);
            if (Firing.TargetingEntry is StackEntry entry && StackEntry.SourceObjectOf(entry) is { } target) held.Add(target);
            held.AddRange(_held.Objects);
            held.AddRange(AlsoHeld);
            lock (_firingStamps)
            {
                foreach (var stamp in _firingStamps)
                {
                    if (stamp.Object is { } waiting) held.Add(waiting);
                }
                foreach (var stamp in _entryStamps.Values)
                {
                    if (stamp.Object is { } waiting) held.Add(waiting);
                }
            }

            return held;
        }
    }

    /// <summary>For an ability a resolving spell or ability made (CR 603.7): the
    /// object its source was then. Null for an ability of the card itself.</summary>
    private protected virtual ObjectRef? SourceObjectWhenCreated => null;

    /// <summary>CR 701.27g. The source's transform count when the delayed ability was created.</summary>
    private protected virtual int? SourceTransformsWhenCreated => null;

    /// <summary>What a subclass refers to besides its source and the object
    /// that triggered it.</summary>
    private protected virtual IEnumerable<ObjectRef> AlsoHeld => [];

    /// <summary>CR 603.7c — the ability was created to act on objects and none
    /// of them is still that object: it resolves and does nothing.</summary>
    private protected virtual bool HasNothingLeftToActOn => false;

    /// <summary>Stamp the source's controller as the ability triggers, and keep
    /// this firing's <see cref="SourceObject"/> (named by
    /// <see cref="NameSourceObject"/>) and controller for its stack entry;
    /// <paramref name="source"/> is supplied for a look-back trigger.</summary>
    internal void NoteSourceWhenTriggered(bool waitsForTheStack, TriggerSourceAtMove? source = null)
    {
        ControllerWhenTriggered = source?.Controller ?? ControllerNow();
        if (ControllerWhenTriggered is null && waitsForTheStack && HasTypedMode) ControllerWhenTriggered = _builtFor;
        _sourceHistory = source?.History ?? Layers.DurationHistory.Of(Source);
        if (waitsForTheStack) lock (_firingStamps) _firingStamps.Enqueue((SourceObject, ControllerWhenTriggered, _sourceHistory));
    }

    /// <summary>The queued firings were dropped without reaching the stack.</summary>
    internal void ForgetQueuedFirings()
    {
        lock (_firingStamps) _firingStamps.Clear();
    }

    /// <summary>The newest queued firing was undone (CR 734.1).</summary>
    internal void ForgetLatestFiring()
    {
        lock (_firingStamps)
        {
            if (_firingStamps.Count > 0) _firingStamps = new(_firingStamps.Take(_firingStamps.Count - 1));
        }
    }

    /// <summary>The object the firing on the stack as entry <paramref name="entryId"/> is about.</summary>
    internal ObjectRef? SourceObjectOf(Guid entryId)
    {
        lock (_firingStamps) return _entryStamps.TryGetValue(entryId, out var stamp) ? stamp.Object : SourceObject;
    }

    /// <summary>A firing was put on the stack as entry <paramref name="entryId"/>.</summary>
    internal void OnPutOnStack(Guid entryId)
    {
        lock (_firingStamps)
        {
            var (source, controller, history) = _firingStamps.Count > 0
                ? _firingStamps.Dequeue()
                : (SourceObject, ControllerWhenTriggered, _sourceHistory);
            var transforms = _modalState is CopiedTrigger copied ? copied.SourceTransforms
                : this is DelayedTriggeredAbility ? SourceTransformsWhenCreated
                : (Source as Card)?.MdfcState?.TransformCount;
            if (HasTypedMode)
            {
                // CR 603.3c, 700.2b: the entry is committed. Copies and restored stack entries have
                // a chosen mode of their own but never prepare a new use.
                if (_modalState is PendingModeHistory { AnnouncementTurn: { } turn } pending
                    && Program is Simulation.TriggerProgram.ModeHistoryFrameProgram program)
                    pending.Ledger.NoteUsedOnTurn(program.ModeKeys[_chosenModes![0]], turn);
                SaveMode(entryId, new(_chosenModes!, ModalPlay));
                _chosenModes = null;
            }
            _entryStamps[entryId] = (source, controller, transforms, history);
        }
    }

    /// <summary>Stack entry <paramref name="entryId"/> was removed without
    /// resolving (countered): its firing's stamp is dropped.</summary>
    internal void ForgetStackEntry(Guid entryId)
    {
        lock (_firingStamps)
        {
            _entryStamps.Remove(entryId);
            if (_modalState is ModalStackState state && state.Entry?.Id == entryId) state.Entry = null;
        }
    }

    /// <summary>Stack entry <paramref name="entryId"/> left the stack (to
    /// resolve): its firing's stamp is the current one.</summary>
    internal void OnTakenFromStack(Guid entryId)
    {
        lock (_firingStamps)
        {
            if (_entryStamps.Remove(entryId, out var stamp))
                (SourceObject, ControllerWhenTriggered, _sourceTransformCount, _sourceHistory) = stamp;
            if (_modalState is ModalStackState state && state.Entry is { } entry && entry.Id == entryId)
            {
                state.Entry = null;
                (_chosenModes, state.Trace) = (entry.Mode.Choice, entry.Mode.Trace);
                (Firing, CopyEffect, CopiedFlipFace) = (entry.Firing, entry.CopyEffect, entry.CopiedFlipFace);
            }
        }
    }

    public TriggeredAbility(
        object source,
        Player controller,
        ITriggerCondition condition,
        IEnumerable<ITarget>? targets = null,
        IEnumerable<IEffect>? effects = null,
        Func<bool>? interveningIf = null,
        IEnumerable<ZoneType>? activeZones = null,
        IEnumerable<TargetRequest>? targetRequests = null,
        Func<bool>? activeWhen = null,
        ModeRequest? modeRequest = null,
        Game.DamageDivisionSpec? damageDivision = null,
        OptionalTriggerPrompt? optionalPrompt = null,
        Func<TriggeredAbility, bool>? interveningIfFor = null,
        Func<TriggeredAbility, IReadOnlyList<TargetRequest>>? targetRequestsFor = null)
        : this(source, controller, condition, targets, effects, interveningIf, activeZones, targetRequests, activeWhen,
            modeRequest, damageDivision, optionalPrompt, interveningIfFor, targetRequestsFor, restored: null)
    {
    }

    /// <summary>The ability built for a copy of the game to carry a firing (#6048): with
    /// <paramref name="restored"/>, the identity that firing had, and none taken from the copy's own id
    /// sequence, replay slots or clock. Null is the ordinary construction.</summary>
    internal TriggeredAbility(
        Simulation.TriggerIdentity? restored,
        object source,
        Player controller,
        ITriggerCondition condition,
        IEnumerable<IEffect> effects,
        IEnumerable<ZoneType>? activeZones = null,
        IEnumerable<TargetRequest>? targetRequests = null,
        OptionalTriggerPrompt? optionalPrompt = null,
        Func<TriggeredAbility, bool>? interveningIfFor = null)
        : this(source, controller, condition, null, effects, null, activeZones, targetRequests, null,
            null, null, optionalPrompt, interveningIfFor, null, restored)
    {
    }

    internal TriggeredAbility(
        object source,
        Player controller,
        ITriggerCondition condition,
        IEnumerable<ITarget>? targets,
        IEnumerable<IEffect>? effects,
        Func<bool>? interveningIf,
        IEnumerable<ZoneType>? activeZones,
        IEnumerable<TargetRequest>? targetRequests,
        Func<bool>? activeWhen,
        ModeRequest? modeRequest,
        Game.DamageDivisionSpec? damageDivision,
        OptionalTriggerPrompt? optionalPrompt,
        Func<TriggeredAbility, bool>? interveningIfFor,
        Func<TriggeredAbility, IReadOnlyList<TargetRequest>>? targetRequestsFor,
        Simulation.TriggerIdentity? restored)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        _builtFor = controller ?? throw new ArgumentNullException(nameof(controller));
        Condition = condition ?? throw new ArgumentNullException(nameof(condition));
        _ = Condition.ZoneTiming; // Reject an unclassified zone-change condition at construction.
        ActiveWhen = activeWhen;

        var identity = restored ?? FreshIdentity(Source);
        (Id, ReplayTriggerSlot, Timestamp) = (identity.Id, identity.ReplaySlot, identity.Timestamp);
        _resolutionState = ResolutionState.NotResolving();
        _interveningIfFor = interveningIfFor;
        InterveningIf = interveningIfFor is null ? interveningIf : () => interveningIfFor(this);
        ActiveZones = activeZones is null
            ? DefaultActiveZones
            : new HashSet<ZoneType>(activeZones);

        _targetRequestsFor = targetRequestsFor;
        TargetRequests = targetRequestsFor?.Invoke(this)
            ?? (targetRequests is null
                ? Array.Empty<TargetRequest>()
                : targetRequests.ToList().AsReadOnly());

        ModeRequest = modeRequest;
        DamageDivision = damageDivision;
        OptionalPrompt = optionalPrompt;

        if (targets != null)
        {
            _targets.AddRange(targets);
        }

        if (effects != null)
        {
            _effects.AddRange(effects);
        }
    }

    // The order is shared by normal construction and CR 707.10 copies, for replay.
    internal static Simulation.TriggerIdentity FreshIdentity(object source)
    {
        var id = DeterministicIdScope.NewId();
        var slot = (source as Card)?.NextReplayTriggerSlot();
        return new(id, LogicalClockScope.Current.NextTimestamp(), slot);
    }

    /// <summary>The firing a fork carries, waiting or on the stack (CR 603.3, 603.10a).</summary>
    internal Simulation.TriggerOccurrence ExportOccurrence(Guid? entryId,
        ref Dictionary<TriggeredAbility, Queue<Simulation.TriggerOccurrence>>? remaining)
    {
        lock (_firingStamps)
        {
            if (entryId is null && remaining is not null && remaining.TryGetValue(this, out var rest))
                return rest.Dequeue();

            var (source, controller, transforms, history) = (SourceObject, ControllerWhenTriggered, _sourceTransformCount, _sourceHistory);
            if (entryId is { } entry && _entryStamps.TryGetValue(entry, out var held))
                (source, controller, transforms, history) = held;
            else if (entryId is null && _firingStamps.Count > 1)
            {
                // A reused registration can be waiting more than once. Read its FIFO without consuming stamps.
                rest = new(_firingStamps.Count);
                foreach (var stamp in _firingStamps)
                    rest.Enqueue(ReadOccurrence(null, stamp.Object, stamp.Controller, null, stamp.History));
                (remaining ??= new(ReferenceEqualityComparer.Instance)).Add(this, rest);
                return rest.Dequeue();
            }
            else if (entryId is null && _firingStamps.TryPeek(out var waiting))
                (source, controller, history) = waiting;
            return ReadOccurrence(entryId, source, controller, transforms, history, entryId is { } id ? ModalEntryOf(id) : null);
        }
    }

    private Simulation.TriggerOccurrence ReadOccurrence(Guid? entryId, ObjectRef? source, Player? controller,
        int? transforms, Layers.DurationHistory? history, ModalEntry? modal = null)
    {
        var stacked = entryId is not null;
        return new(new(Id, Timestamp, ReplayTriggerSlot), entryId, source, controller, transforms, history,
            modal?.Firing ?? Firing, modal?.CopyEffect ?? CopyEffect,
            modal is { } announced ? announced.CopiedFlipFace : CopiedFlipFace,
            GrantedByConditionalSelfGrant, IsGranted,
            stacked ? _held : null, stacked ? AnnouncedTargetCeilings : null, stacked ? TargetSeats : null, modal?.Mode,
            stacked ? _chosenDamageDivision : null, stacked ? CopyState?.AbilityId : null);
    }

    // CR 603.3d, 400.7, 707.10: the materializer imports the choices and their held objects.
    // The caller then places the firing on its route (live push, restored entry or queue).
    internal void ImportOccurrence(Simulation.TriggerOccurrence occurrence)
    {
        _held = occurrence.Targets ?? HeldTargets.None;
        AnnouncedTargetCeilings = occurrence.Ceilings;
        TargetSeats = occurrence.Seats;
        _chosenDamageDivision = occurrence.Division;
        _chosenModes = occurrence.Mode?.Choice;
        if (occurrence.CopiedAbilityId is { } id)
            _modalState = new CopiedTrigger(occurrence.Mode?.Trace, occurrence.Transforms, id);
        Firing = occurrence.Firing;
        SourceObject = occurrence.SourceObject;
        ControllerWhenTriggered = occurrence.Controller;
        _sourceHistory = occurrence.History;
        CopyEffect = occurrence.CopyEffect;
        CopiedFlipFace = occurrence.CopiedFlipFace;
        GrantedByConditionalSelfGrant = occurrence.GrantedByConditionalSelfGrant;
        IsGranted = occurrence.IsGranted;
    }

    internal void RestoreOccurrencePlacement(Simulation.TriggerOccurrence occurrence, TriggeredAbility? registered)
    {
        _firingOf = registered;
        IsRestoredOccurrence = true;
        if (occurrence.EntryId is { } entry)
        {
            _entryStamps[entry] = (occurrence.SourceObject, occurrence.Controller, occurrence.Transforms, occurrence.History);
            if (occurrence.Mode is { } announced) SaveMode(entry, announced);
            _chosenModes = null;
        }
        else
            _firingStamps.Enqueue((occurrence.SourceObject, occurrence.Controller, occurrence.History));
    }

    /// <summary>
    /// A registration carried into a copy of the game is the ability that is ready to trigger, not a
    /// firing of it: whatever the firings of the live game left on it is theirs (#6048). Its identity,
    /// registration and the turn's uses stay.
    /// </summary>
    internal void ClearOccurrenceState()
    {
        if (_resolutionState.ResolvedAt is not null) _resolutionState = ResolutionState.NotResolving();
        ForgetChoices(forGameCopy: true);
        _modalState = null;
        _firingStamps.Clear();
        _entryStamps.Clear();
        BeingAnnounced = false;
        Firing = default;
        SourceObject = null;
        ControllerWhenTriggered = null;
        _sourceTransformCount = null;
        _sourceHistory = null;
    }

    /// <summary>
    /// CR 707.2, 603.6a — a copied trigger starts with its own firing state. Its
    /// condition, target requests and effects can close over both its source and
    /// the registered ability itself (for example to read the chosen targets).
    /// </summary>
    public TriggeredAbility RebindTo(object newSource, Player newController)
    {
        ArgumentNullException.ThrowIfNull(newSource);
        ArgumentNullException.ThrowIfNull(newController);
        var binding = Simulation.SimRebinder.ForCopiedAbility(Source, newSource, _builtFor, newController);
        var copy = (TriggeredAbility)binding.Rebind(this)!;
        copy.StartAsCopiedAbility();
        return copy;
    }

    internal void StartAsCopiedAbility()
    {
        Id = DeterministicIdScope.NewId();
        if (Program is Simulation.TriggerProgram.ModeHistoryFrameProgram program)
            Program = new Simulation.TriggerProgram.ModeHistoryFrameProgram(program.Frame, Id, program.ModeKeys.Length)
                { Granter = program.Granter };
        ReplayTriggerSlot = (Source as Card)?.NextReplayTriggerSlot();
        Timestamp = LogicalClockScope.Current.NextTimestamp();
        _resolutionState = ResolutionState.NotResolving();
        _held = HeldTargets.None;
        AnnouncedTargetCeilings = null;
        TargetSeats = null;
        _chosenModes = null;
        _modalState = null;
        _chosenDamageDivision = null;
        _firingStamps = new();
        _entryStamps = new();
        _firingOf = null;
        IsRestoredOccurrence = false;
        BeingAnnounced = false;
        Firing = default;
        SourceObject = null;
        ControllerWhenTriggered = null;
        _sourceTransformCount = null;
        _sourceHistory = null;
        if (_targetRequestsFor is { } requests) TargetRequests = requests(this);
    }

    // #4130 — the registered ability this firing was copied from, when the
    // ability triggered again while an earlier firing was still pending or on
    // the stack (see NewFiring). Null on the registered ability itself.
    private TriggeredAbility? _firingOf;

    /// <summary>
    /// #4130 / CR 603.3 — a fresh typed modal firing, or a second legacy firing while an earlier one
    /// is still pending or on the stack. Each firing is its own object on the
    /// stack (CR 113.7a: an ability on the stack is independent of its source),
    /// so it keeps its own targets, modes, damage division and triggering
    /// player. While the copy resolves, those choices are lent to this
    /// registered ability, so effect closures that read the registered
    /// ability's <see cref="ChosenTargets"/> see the resolving firing's.
    /// </summary>
    internal bool IsFiringOf(TriggeredAbility registered) =>
        ReferenceEquals(this, registered) || ReferenceEquals(_firingOf, registered);

    internal TriggeredAbility NewFiring()
    {
        var copy = FreshInstance();
        copy._firingOf = RegisteredOriginal;
        if (_interveningIfFor is { } ask) copy.InterveningIf = () => ask(copy);
        if (_targetRequestsFor is { } requests) copy.TargetRequests = requests(copy);
        return copy;
    }

    private TriggeredAbility FreshInstance()
    {
        var copy = (TriggeredAbility)MemberwiseClone();
        copy.Id = DeterministicIdScope.NewId();
        copy.ReplayTriggerSlot = (Source as Card)?.NextReplayTriggerSlot();
        copy.IsRestoredOccurrence = false;
        copy._resolutionState = ResolutionState.NotResolving();
        copy.BeingAnnounced = false;
        copy._held = HeldTargets.None;
        copy.AnnouncedTargetCeilings = null;
        copy.TargetSeats = null;
        copy._chosenModes = null;
        copy._modalState = null;
        copy._chosenDamageDivision = null;
        // CR 603.3 / 400.7 — the firing is stamped when it is queued (its own
        // source stamp, its own stack entry): it must not share the registered
        // ability's per-firing stamps (#4179).
        copy._firingStamps = new();
        copy._entryStamps = new();
        return copy;
    }

    /// <summary>
    /// Store the targets chosen by the controller's agent. Called by
    /// <see cref="TriggerManager.PutPendingTriggersOnStackAsync"/> immediately
    /// before pushing the ability onto the stack.
    /// </summary>
    public void SetChosenTargets(IReadOnlyList<IReadOnlyList<object>> chosen) => _held = HeldTargets.Take(chosen);

    internal HeldTargets HeldTargetsForChange => _held;

    internal void CommitTargetChange(HeldTargets targets, IReadOnlyList<Game.DamageAllocation>? division)
    {
        _held = targets;
        _chosenDamageDivision = division;
    }

    /// <summary>
    /// CR 608.2b — every target this ability chose has become illegal: it
    /// does not resolve. #4601: each target is judged by its requirement's
    /// <see cref="TargetRequest.Spec"/> through
    /// <see cref="Majik.Core.Targeting.TargetEvaluator"/>, the evaluation it was
    /// chosen from: a card that changed zones since it was chosen is a new
    /// object (CR 400.7, <see cref="HeldTarget"/>), and otherwise it must still
    /// be a candidate, judged now for this ability's controller (its filter's
    /// riders, Seal Away's "tapped creature" that untapped, #4403; and
    /// targetability, CR 115.4: hexproof, shroud or protection gained in
    /// response). With no target chosen, nothing is judged.
    /// </summary>
    public bool EveryChosenTargetIsIllegal(GameContext? game) => !RecheckTargets(game).Resolves;

    /// <summary>CR 608.2b (#4601) — this ability's targets still legal, per
    /// slot, as the objects they are now, and whether it resolves at all.</summary>
    internal (IReadOnlyList<IReadOnlyList<object>> Legal, bool Resolves) RecheckTargets(GameContext? game)
    {
        var (legal, resolves) = TargetEvaluator.Recheck(EffectiveTargetRequests, _held, game,
            TargetChooser.ForTrigger(this), DamageDivisionSlot);
        return (resolves && TargetSeats is { } seats ? seats.Combine(legal) : legal, resolves);
    }

    /// <summary>
    /// CR 700.2d / CR 603.3 — store the mode index(es) chosen by the
    /// controller's agent for this modal trigger. Called by
    /// <see cref="TriggerManager.PutPendingTriggersOnStackAsync"/> immediately
    /// before pushing the ability onto the stack, mirroring
    /// <see cref="SetChosenTargets"/>. The recorded modes are threaded into
    /// <see cref="ResolutionContext.ChosenModes"/> at resolution.
    /// </summary>
    public void SetChosenModes(IReadOnlyList<int>? chosen)
    {
        if (HasTypedMode && chosen is not null)
        {
            if (!ModeChoiceFits(chosen))
                throw new ArgumentException("The chosen modes must fit the trigger's mode request.", nameof(chosen));
            chosen = System.Collections.Immutable.ImmutableArray.CreateRange(chosen);
        }
        _chosenModes = chosen;
    }

    internal bool ModeChoiceFits(IReadOnlyList<int> chosen) => ModeRequest is { } request
        && chosen.Count >= Math.Max(1, request.MinModes) && chosen.Count <= request.MaxModes
        && chosen.All(index => (uint)index < (uint)request.Modes.Count)
        && chosen.Distinct().Count() == chosen.Count;

    /// <summary>
    /// CR 601.2d / CR 119.4 — store the per-target damage split chosen by the
    /// controller's agent for this trigger's <see cref="DamageDivision"/>.
    /// Called by <see cref="TriggerManager.PutPendingTriggersOnStackAsync"/>
    /// immediately after <see cref="SetChosenTargets"/> and before pushing the
    /// ability onto the stack, mirroring <see cref="SetChosenModes"/>. The
    /// recorded allocations are threaded into
    /// <see cref="ResolutionContext.DamageDivision"/> at resolution.
    /// </summary>
    public void SetChosenDamageDivision(IReadOnlyList<Game.DamageAllocation>? chosen) =>
        _chosenDamageDivision = chosen;

    // CR 113.6, 702.26b. A registration can stay in its zone while its source cannot trigger.
    internal static bool ActiveInSourceZone(ITriggeredAbility ability, ICard card) =>
        card is not Permanent { IsPhasedOut: true } && ability.ActiveZones.Contains(card.Zone);

    public bool IsTriggered(GameEvent e) => IsTriggered(e, null);

    internal bool IsTriggered(GameEvent e, TriggerSourceAtMove? source) => IsTriggered(e, source, out _);

    internal bool IsTriggered(GameEvent e, TriggerSourceAtMove? source, out int occurrences)
    {
        occurrences = 0;
        if (e is null) return false;
        if (Program is Simulation.TriggerProgram.RepeatingProgram delayed && e.Timestamp <= delayed.Created)
            return false;
        if (source is null)
        {
            if (Source is ICard card && !ActiveInSourceZone(this, card) && this is not DelayedTriggeredAbility
                && (card is Permanent { IsPhasedOut: true } || LookedBackAtDeparture(e, card) is null))
                return false;
            if (!IsActiveFace()) return false;
        }

        var previous = _readingSource;
        _readingSource = source;
        var chosen = e as Domain.DomainEvents.TargetsChosenEvent;
        try
        {
            if (chosen is not null && Condition is PermanentsBecomeTargetsCondition perPermanent)
            {
                occurrences = perPermanent.Count(chosen, this);
                if (!perPermanent.KeepsTargetingEntry(this)) chosen = null;
            }
            else if (Condition.Matches(e, this)) occurrences = 1;
            if (occurrences == 0) return false;
        }
        finally
        {
            _readingSource = previous;
        }

        // CR 400.7, 608.2h, 707.10. Bind only a matching, genuine cast. This firing keeps the
        // exact spell even if its card leaves the stack and is cast again before resolution.
        if (e is Domain.DomainEvents.SpellCastEvent castEvent
            && Program is { NamesTriggeringCast: true })
        {
            if (castEvent.Spell is not Spells.Spell
                { IsCopy: false, Card: Card { Zone: ZoneType.Stack, HasLeftTheGame: false } castCard, SourceObject: { } castObject } exact
                || castCard.Ref != castObject)
            {
                occurrences = 0;
                return false;
            }

            SpellCopier.RetainCast(exact);
            SetTriggeringCastSpell(exact);
        }

        // CR 508.1b, 802.2a — each firing keeps its own attack, so two creatures
        // attacking two players give two firings with two defending players.
        Firing = Firing with
        {
            CastX = e switch
            {
                _ when Program is Simulation.TriggerProgram.RepeatingProgram registration => registration.X,
                Domain.DomainEvents.SpellCastEvent cast => cast.Spell.ChosenX,
                CardMovedEvent { ToZone: ZoneType.Battlefield } entry when ReferenceEquals(entry.Card, Source) => entry.CastX,
                _ => null,
            },
            // A cast that counts targets already saved the announced count while matching (CR 601.2c, 603.2).
            Amount = e is Domain.DomainEvents.SpellCastEvent castAmount
                ? Program?.FiringFrame?.ReadsTriggeringCastKicks == true
                    ? (castAmount.Spell as Spells.Spell)?.Kicks.Total ?? 0 // CR 702.33d, 603.4
                    : CapturesSpellManaValue ? castAmount.AnnouncedManaValue : Firing.Amount
                : Firing.Amount,
            // CR 205.2a, 601.2i, 608.2h: keep the announced face's types, even if the spell leaves the stack.
            CastTypes = Program?.FiringFrame is { ReadsTriggeringCastTypes: true }
                && e is Domain.DomainEvents.SpellCastEvent castTypes
                ? (ushort)CardTypeRules.Mask(CurrentCharacteristics.Types(castTypes.Spell.Card)) : (ushort)0,
            EncodedCastManaSpent = Program?.FiringFrame is { ReadsTriggeringCastManaSpent: true }
                && e is Domain.DomainEvents.SpellCastEvent { Spell: Spells.Spell { IsCopy: false } committed }
                ? ~Definitions.QuantityDef.TriggeringCastManaSpent.Measure(committed.ManaSpent) : 0,
            TreasureManaSpent = e is Domain.DomainEvents.SpellCastEvent { Spell: Spells.Spell paid }
                && ReadsTreasureManaSpent && paid.ManaSpent.Treasure > 0,
            TargetingEntry = chosen?.TargetingEntry,
            Attack = (e as Domain.DomainEvents.CreatureAttacksEvent)?.Attack
                ?? (e as Domain.DomainEvents.BlockChangeEvent)?.Attack,
        };
        // CR 603.2, 800.4i. The trigger has named its player. The attacked player is part of the attack (CR 508.1b).
        // Keep that player's last battlefield if they leave.
        if (NamedPlayerCount is { } count)
        {
            if (count.Who == Definitions.QuantityDef.CountedPlayer.AttackedPlayer)
                SetTriggeringPlayer(Firing.Attack?.Attacked as Player);
            if (TriggeringPlayer is { } counted) counted.Game?.TrackDepartureBattlefield(counted);
        }
        // CR 608.2h. Only an interested frame keeps the exact spell and asks its card to freeze power at departure.
        if (ReadsCastSpellPower && e is Domain.DomainEvents.SpellCastEvent
            { Spell: Spells.Spell { IsCopy: false, Card: Card { Zone: ZoneType.Stack } spellCard, SourceObject: { } named } spell }
            && spellCard.Ref == named)
        {
            spellCard.TrackCastSpellPower(spell.Controller);
            Firing = Firing with { Object = new TriggeringObject(spellCard, named), CastSpell = spell };
        }
        return true;
    }

    public bool CanBePutOnStack() => CanBePutOnStack(null);

    /// <summary>Whether the printed "if" (CR 603.4) already fails for the source as it is, before any event. Only a condition
    /// on the source itself can say so: one about the event, the players or the battlefield may come true with the event.</summary>
    public bool SourceAlreadyFailsItsIf =>
        Definition?.If is { AsksTheSource: true } condition && Source is Permanent source && !condition.Holds(source, Controller);

    // A preview supplies its own declaration for the first CR 603.4 check without installing the combat in the game.
    internal GameEvent? EventForTriggerCheck { get; private set; }

    internal bool CanBePutOnStack(TriggerSourceAtMove? source, GameEvent? occurrence = null)
    {
        if (InterveningIf is null) return true;
        var previous = _readingSource;
        var previousEvent = EventForTriggerCheck;
        _readingSource = source;
        EventForTriggerCheck = occurrence;
        try
        {
            return InterveningIf();
        }
        finally
        {
            _readingSource = previous;
            EventForTriggerCheck = previousEvent;
        }
    }

    // Direct event constructions do not have a ZoneService snapshot.
    private CardMovedEvent? LookedBackAtDeparture(GameEvent? e, ICard card)
    {
        if (e is null || Condition.TimingFor(e) != ZoneTriggerTiming.LookBack) return null;
        var move = e is PermanentSacrificedEvent sacrifice ? sacrifice.Move : e as CardMovedEvent;
        return move is not null && ReferenceEquals(move.DepartedCard, card) && ActiveZones.Contains(move.FromZone)
            ? move : null;
    }

    /// <summary>
    /// PLAN 01 — resolve the triggered ability's effects (CR 608) on the
    /// async path. Builds a <see cref="ResolutionContext"/> from this
    /// ability's <see cref="Controller"/> + <see cref="ChosenTargets"/> and
    /// the resolver-supplied <paramref name="agent"/> / <paramref name="game"/>
    /// / <paramref name="ct"/>, then awaits each effect in declaration order.
    /// </summary>
    public async ValueTask ResolveAsync(
        IPlayerAgent? agent,
        GameContext? game,
        CancellationToken ct = default)
    {
        if (_resolutionState.IsResolving)
        {
            throw new InvalidOperationException("Ability is already resolving");
        }

        _resolutionState = ResolutionState.Resolving();

        // STAGE 1 — expose the trigger's own source (when it is a battlefield
        // permanent) so effects can read "their source" generically off the
        // context (CR 113.7) rather than capturing a specific permanent.
        // CR 603.7d–e: a delayed ability keeps its source card, including an instant or sorcery.
        var rc = ResolutionContext.For(
                Controller, agent, game, _held.Chosen, ct, source: Source as Permanent,
                sourceCard: this is DelayedTriggeredAbility ? Source as ICard : null)
            with
            {
                TriggeringPlayer = TriggeringPlayer,
                Granter = (Program as Simulation.TriggerProgram.FrameProgram)?.Granter,
                PreviousMonarch = Firing.PreviousMonarch,
                TriggeringObject = TriggeringObject,
                TriggeringDamageSource = Firing.DamageSource,
                TriggeringObjects = TriggeringObjects,
                TriggeringAmount = TriggeringAmount,
                TriggeringCastManaSpent = TriggeringCastManaSpent,
                TriggeringCastTypes = (ResolvingSpellKinds)Firing.CastTypes,
                TriggeringAttack = TriggeringAttack,
                TargetingEntry = Firing.TargetingEntry,
                TriggeringCastSpell = Firing.CastSpell,
                ReadsCastSpellPower = ReadsCastSpellPower,
                SourceObject = SourceObject,
                SourceHistory = _sourceHistory,
                ResolutionHistory = Layers.DurationHistory.Of(Source),
                SourceTransformsWhenTriggered = _sourceTransformCount,
                CopyEffect = CopyEffect,
                ChosenX = Firing.CastX,
                ChosenModes = _chosenModes,
                DamageDivision = _chosenDamageDivision,
            };

        // CR 608.2b — every target illegal: the ability does not resolve, and
        // none of it happens (its "you may" is not asked). #4601: otherwise it
        // does as much as it can and acts on no illegal target: its effects see
        // only the targets still legal.
        var recheck = RecheckTargets(game);
        if (!recheck.Resolves)
        {
            _resolutionState = ResolutionState.Resolved(DateTime.UtcNow);
            return;
        }
        if (!ReferenceEquals(recheck.Legal, _held.Chosen)) rc = rc with { ChosenTargets = recheck.Legal };

        // CR 603.7c / 400.7 — a delayed ability created for objects that have
        // all become new objects affects none of them.
        if (HasNothingLeftToActOn)
        {
            _resolutionState = ResolutionState.Resolved(DateTime.UtcNow);
            ForgetChoices();
            return;
        }

        // CR 603.5 / CR 117.x — an OPTIONAL ("you may") trigger asks its
        // controller at resolution whether to perform the instruction. On a NO
        // the ability resolves as a no-op (no effects run). The agent is the
        // resolver-supplied one, falling back to whoever answers for the
        // controller. Nobody at all ⇒ auto-take, preserving the legacy
        // mandatory-resolution posture every pre-gate "you may" trigger relied
        // on.
        if (OptionalPrompt is { } may)
        {
            var decisions = Decisions.PlayerDecisions.Of(Controller, agent);
            var offer = OptionalOffer(rc, may);
            if (offer is not { } question
                || (decisions.IsSeated(Controller)
                    && !await decisions.Ask(new Decisions.YesNo(
                        Controller,
                        new Decisions.DecisionContext(Decisions.DecisionReason.May, question.Question)
                        {
                            Intent = question.Intent,
                            SourceName = (Source as Majik.Core.Cards.ICard)?.Name,
                        })
                        {
                            AbilityKey = RememberKey(may, question),
                            ContinuesChoiceCircle = BotChoiceCircle.Decline(this, rc.ChosenTargets),
                        }, ct).ConfigureAwait(false)))
            {
                _resolutionState = ResolutionState.Resolved(DateTime.UtcNow);
                ForgetChoices();
                return;
            }

            // The targeted fight can suspend while the controller decides. Use the same
            // announced object after that pause, including if a participant left (CR 400.7, 608.2b).
            if (Program is Simulation.TriggerProgram.FrameProgram { Frame.OptionalFight: not null }
                && rc.ChosenTargets.Count > 0)
            {
                recheck = RecheckTargets(game);
                if (!recheck.Resolves)
                {
                    _resolutionState = ResolutionState.Resolved(DateTime.UtcNow);
                    ForgetChoices();
                    return;
                }
                if (!ReferenceEquals(recheck.Legal, rc.ChosenTargets)) rc = rc with { ChosenTargets = recheck.Legal };
            }
        }

        // Attribute any counter performed during this ability's resolution to
        // its controller — "a spell or ability you control counters a spell"
        // (Baral, Chief of Compliance). Mystic Snake / Voidslime counter their
        // target as part of resolving here. Restored afterward.
        var stack = game?.Stack;
        var previousResolutionController = stack?.CurrentResolutionController;
        if (stack is not null) stack.CurrentResolutionController = Controller;
        // #4130 — a second firing lends its choices to the registered ability
        // while it resolves (see NewFiring), and takes the registered ability's
        // own back afterwards.
        var lent = _firingOf?.Lend(_held, TargetSeats, _chosenModes, _chosenDamageDivision, Firing,
            (SourceObject, ControllerWhenTriggered));
        var outer = Resolving.Value;
        Resolving.Value = new TargetReadScope(this);
        try
        {
            foreach (var effect in Controller.Game?.ProofObservers?.Activation?.Resolving(this) ?? _effects)
            {
                await effect.ExecuteAsync(rc).ConfigureAwait(false);
                await rc.AwaitReturnsAsync().ConfigureAwait(false);
            }
            Controller.Game?.ProofObservers?.Activation?.Resolved(this);
            ModalResolutionTrace.Resolved(Controller, ModalPlay);
        }
        finally
        {
            if (stack is not null) stack.CurrentResolutionController = previousResolutionController;
            Resolving.Value = outer;
            if (lent is { } back)
                _firingOf!.Lend(back.Targets, back.Seats, back.Modes, back.Division, back.Firing, back.Stamp);
        }

        _resolutionState = ResolutionState.Resolved(DateTime.UtcNow);
        ForgetChoices();
    }

    /// <summary>
    /// The name of this ability that a remembered answer is kept under: the same for each card of
    /// that name, another for each other ability of it. Null when the question must be asked every
    /// time: the firing has its own targets, modes or damage division (CR 603.3c, 603.3d), what is
    /// offered was changed for this firing, the instruction is not
    /// <see cref="RememberableInstruction"/>, or the name of the source does not say which ability
    /// this is or whose permanent it acts on (<see cref="PrintedOnItsSource"/>).
    /// </summary>
    internal string? RememberKey(OptionalTriggerPrompt declared, OptionalTriggerPrompt offered)
    {
        if (TargetRequests.Count > 0 || ModeRequest is not null || DamageDivision is not null
            || offered != declared || !declared.Rememberable
            || Source is not Majik.Core.Cards.Card card
            || card is Permanent { IsPresentOnBattlefield: true } permanent
                && !ReferenceEquals(permanent.Controller, Controller)) return null;
        // Two abilities of a card that ask in the same words are told apart by their order on it.
        var order = 0;
        foreach (var ability in card.Abilities)
        {
            if (ability is not TriggeredAbility { PrintedOnItsSource: true } printed) continue;
            if (ReferenceEquals(printed, RegisteredOriginal)) return $"{card.Name}|{order}|{declared.Question}";
            if (printed.OptionalPrompt?.Question == declared.Question) order++;
        }
        return null;
    }

    /// <summary>Whether the card this is on prints it, so that the card's name and this ability's place
    /// identify it: not gained (CR 613.1f), not a copy's (CR 707.2), and not a token's, whose name
    /// does not say what it does (CR 111.4).</summary>
    private bool PrintedOnItsSource => !IsGranted && CopyEffect == default && Source is not Permanent { IsToken: true };

    private static bool AimsOnlyAtOwnPermanents(IReadOnlyList<IReadOnlyList<object>> chosen, Player controller)
    {
        var aimed = false;
        foreach (var slot in chosen)
            foreach (var target in slot)
            {
                if (target is not Majik.Core.Cards.Permanent permanent || !ReferenceEquals(permanent.Controller, controller))
                    return false;
                aimed = true;
            }

        return aimed;
    }

    private OptionalTriggerPrompt? OptionalOffer(ResolutionContext context, OptionalTriggerPrompt offered)
    {
        if (Program?.FiringFrame is not { Optional: true } frame) return offered;
        var controller = context.Controller;
        if (frame.Effect is Definitions.EffectDef.BecomeForm form)
            return offered with
            {
                Intent = Players.Agents.InstructionWorth.SizeOffer(form, new Definitions.EffectContext(context, Source as ICard)),
            };
        // CR 121.3, 121.4, 608.2d: a draw prohibition removes the choice. An empty library does not.
        if (frame.Effect is Definitions.EffectDef.Draw draw)
        {
            if (controller.Replacements?.Prohibits(new DrawCardIntent(controller)) == true) return null;
            // Keep a card for the draw step. The player may still take the draw (CR 121.4, 704.5b).
            if (frame.When is Definitions.TriggerDef.WatchedDamage && draw.Count is Definitions.QuantityDef.Fixed fixedDraw
                && Players.Agents.PairedDrawPolicy.Expected(controller, fixedDraw.Value) >= controller.Zones.Library.Count)
                return offered with { Intent = BotIntent.NoBenefit };
            // The exact public count also lets the bot check its remaining library (CR 401.3, 704.5b).
            return draw.Count is Definitions.QuantityDef.TriggeringCombatDamage or Definitions.QuantityDef.TriggeringEventAmount
                && context.TriggeringAmount is > 0 and var amount && Source is Majik.Core.Cards.ICard card
                ? offered with { Question = $"{card.Name}: draw {amount} {(amount == 1 ? "card" : "cards")}?" }
                : offered;
        }
        if (frame.Effect is Definitions.EffectDef.SwitchPowerAndToughness change && context.Game?.AsSeenBy(controller) is { } position)
        {
            var switchGain = change.Who.Resolve(new Definitions.EffectContext(context, Source as ICard)).OfType<Permanent>()
                .Sum(permanent => SwitchPowerAndToughnessPolicy.TargetValue(position, permanent, beforeAttacks: true));
            return offered with { Intent = switchGain > 0 ? BotIntent.BenefitsTarget : BotIntent.NoBenefit };
        }
        if (BorrowedCreaturePolicy.ControlOf(frame.Effect) is { } control)
            return BorrowedCreaturePolicy.ResolutionGain(frame.Effect, control,
                new Definitions.EffectContext(context, Source as ICard)) > 0
                ? offered : offered with { Intent = BotIntent.NoBenefit };
        if (frame.Effect is Definitions.EffectDef.SearchForLands { Searchers: Definitions.LibrarySearchers.You } search)
        {
            if (Zones.LandSearchRider.AvailableZones(controller, search.Zones, out _) == 0) return null;
            if (Players.Agents.SearchWorth.Gain(controller, search, context.Game) == 0)
                return offered with { Intent = BotIntent.NoBenefit };
        }
        // A "may" that would only remove or harm what the controller controls helps nobody: no bot accepts it.
        if (frame.Effect.DescribeRecipientChange() is { Helps: false, Temporary: false, Returns: false }
            && AimsOnlyAtOwnPermanents(context.ChosenTargets, controller))
            return offered with { Intent = BotIntent.NoBenefit };
        if (context.TriggeringAmount is > 0 and var actual && offered.Question.Contains("that ", StringComparison.Ordinal))
        {
            if (frame.Effect is Definitions.EffectDef.DealDamage { Amount: Definitions.QuantityDef.TriggeringCombatDamage })
                return offered with { Question = offered.Question.Replace("that much", actual.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal) };
            if (frame.Effect is Definitions.EffectDef.CreateCreatureTokens { Count: Definitions.QuantityDef.TriggeringEventAmount })
                return offered with { Question = offered.Question.Replace("that many creature tokens",
                    actual == 1 ? "1 creature token" : $"{actual} creature tokens", StringComparison.Ordinal) };
        }
        if (frame.Effect is Definitions.EffectDef.ReorderLibraryTop { Owner: null, Pick: null } look
            && Players.Agents.BotPolicies.TopSelection.Gain(controller, controller, look) == 0)
            return offered with { Intent = BotIntent.NoBenefit };
        // Damage to a group also hits its own side, so the board decides whether it gains (CR 603.5).
        if (frame.Effect is Definitions.EffectDef.DealDamage damage
            && Players.Agents.GroupDamageWorth.ShapeOf(damage) is not null && Source is ICard dealer
            && context.Game?.AsSeenBy(controller) is { } seen)
            return offered with
            {
                Intent = Players.Agents.GroupDamageWorth.ForResolution(damage, seen, dealer, context.DefendingPlayer) > 0
                    ? BotIntent.Removal : BotIntent.NoBenefit,
            };
        if (frame.Effect is Definitions.EffectDef.KeywordAction action && context.Game is { } game
            && action.Action is Definitions.KeywordActionKind.Goad or Definitions.KeywordActionKind.Suspect)
        {
            var subject = action.Subject?.Resolve(new Definitions.EffectContext(context, Source as ICard));
            var helps = subject?.Any(item => action.InstructionTargetValue(game, item) > 0) == true;
            return offered with { Intent = helps ? BotIntent.Removal : BotIntent.NoBenefit };
        }
        if (frame.Effect is Definitions.EffectDef.RestrictCombat
            { Requirement: { Action: Definitions.DeclarationAction.Block, Opposite: { } blocked } } forced)
        {
            var asked = new Definitions.EffectContext(context, Source as ICard);
            var wanted = context.Game?.AsSeenBy(controller) is { } board
                ? Players.Agents.ForcedBlockForecast.For(board)?.BestBlock(blocked.Resolve(asked).OfType<Permanent>(),
                    forced.Who.Resolve(asked).OfType<Permanent>()) : null;
            return offered with { Intent = wanted is { Worth: > 0 } ? BotIntent.Removal : BotIntent.NoBenefit };
        }
        if (frame.Effect is Definitions.EffectDef.Mill mill)
            return Players.Agents.MillWorth.Offer(mill, new Definitions.EffectContext(context, Source as ICard), offered);
        if (frame.Effect is Definitions.EffectDef.GainLife gain && Source is ICard gainSource)
            return Players.Agents.LifeGainRiderPolicy.Offer(gain, new Definitions.EffectContext(context, gainSource), offered);
        if (frame.Effect is Definitions.EffectDef.AttachSource attach)
        {
            if (attach.Move(new Definitions.EffectContext(context, Source as ICard)) is not { } move) return null;
            return offered with
            {
                Question = $"A{Definitions.EffectDef.AttachSource.Words(move)[1..]}?",
                Intent = Players.Agents.AttachmentWorth.Move(controller, move.Source, move.Bearer) > 0
                    ? offered.Intent : BotIntent.BenefitsOpponent,
            };
        }
        if (frame.OptionalFight is { } fight)
        {
            // CR 608.2d, 701.14b: with a fighter gone there is nothing to choose.
            if (Source is not Majik.Core.Cards.ICard fighterCard || fight.Fighters(context, fighterCard) is not { } pair) return null;
            var first = CardNames.Current(pair.First.Card).Display;
            var second = CardNames.Current(pair.Second.Card).Display;
            return offered with
            {
                Intent = fight.IntentFor(pair, controller),
                Question = first.Length == 0 || second.Length == 0 ? offered.Question : $"Have {first} fight {second}?",
            };
        }
        // CR 400.7, 608.2d: a source that is no longer that permanent cannot become anything.
        if (frame.OptionalEntryCopy is not null)
        {
            if (Source is not Permanent copier || !context.SourceIsStillThatPermanent(copier)
                || TriggeringObject is not { } entered) return null;
            // CR 608.2h: the offer names the object that would be copied, as it last existed if it has left.
            var name = (ObjectViews.Of(entered.Card, entered.Object) is ObjectSnapshot last
                ? last.Names : CardNames.Current(entered.Card)).Display;
            return name.Length == 0 ? offered
                : offered with { Question = $"Have {CardNames.Current(copier).Display} become a copy of {name}?" };
        }
        if (frame.Effect is Definitions.EffectDef.DoubleCounters doubling)
        {
            var view = new Definitions.EffectContext(context, Source as ICard);
            var worth = 0.0;
            foreach (var target in doubling.Who.Resolve(view))
                worth += Players.Agents.DoubleCountersPolicy.Value(target, controller, doubling.Counter);
            return offered with { Intent = worth > 0 ? BotIntent.Buff : BotIntent.BenefitsOpponent };
        }
        // CR 603.5, 611.2a: power or a keyword lent to a creature attacking the controller only hurts them, and
        // nothing but their own permanents made smaller does too: the answer a bot reads.
        if (TurnChangeHurtsTheController(context, controller, frame.Effect))
            return offered with { Intent = BotIntent.BenefitsOpponent };
        // A removal, damage or a tap the controller may decline, with nothing but their own permanents chosen, helps only an
        // opponent: the answer a bot reads (CR 603.5).
        if ((frame.Effect.CountedDamage() ?? frame.Effect) is Definitions.EffectDef.Destroy or Definitions.EffectDef.Exile
                or Definitions.EffectDef.ReturnToOwnersHand { Who: Definitions.Affected.Target }
                or Definitions.EffectDef.Tap { Who: Definitions.Affected.Target }
                or Definitions.EffectDef.DealDamage { Recipient: Definitions.Affected.Target, Players: Definitions.DamagedPlayers.None }
                or Definitions.EffectDef.DoesNotUntapNextStep { TapFirst: true, Who: Definitions.Affected.Target }
            && ChoosesOnlyOwn(context, controller))
            return offered with { Intent = BotIntent.BenefitsOpponent };
        if (frame.When is Definitions.TriggerDef.WatchedDamage
            && frame.Effect is Definitions.EffectDef.ReturnToOwnersHand { Who: Definitions.Affected.Target }
            && context.ChosenTargets is [[Permanent bouncedPermanent]] && context.Game?.AsSeenBy(controller) is { } returningView
            && Players.Agents.WatchedDamageTargets.GivesOpponentAnotherEntry(returningView, bouncedPermanent))
            return offered with { Intent = BotIntent.NoBenefit };
        if (frame.Effect is Definitions.EffectDef.ReturnToOwnersHand { Who: Definitions.Affected.TriggeringPermanent named })
            return Players.Agents.ReturnToHandActivationPolicy.Offer(named, new(context, Source as ICard), controller, offered);
        if (frame.Effect is Definitions.EffectDef.ExileThenReturn returns
            && ReturnGainsNothing(context, controller, frame, returns))
            return offered with { Intent = BotIntent.BenefitsOpponent };
        if (frame.Effect is Definitions.EffectDef.ReturnFromGraveyard { To: Definitions.ReturnTo.Battlefield }
            && ReturnsOnlySecondLegends(context, controller))
            return offered with { Intent = BotIntent.BenefitsOpponent };
        if (frame.Effect is Definitions.EffectDef.PutIntoLibrary placement
            && placement.CostsItsController(new(context, Source as ICard)))
            return offered with { Intent = BotIntent.BenefitsOpponent };
        if (frame.Effect is Definitions.EffectDef.SacrificeSource sacrifice)
            return Source is Permanent sacrificed && context.SourceIsStillThatPermanent(sacrificed)
                && (sacrifice.AtEndOfCombat || Primitives.SacrificeChoice.CanSacrifice(controller, sacrificed, default))
                ? offered : null;
        // CR 400.7, 608.2d: with nothing there to return there is nothing to choose. Only the controller's own can come back: a
        // bot declines, so it never repeats a free return (CR 603.5).
        if (frame.Effect is Definitions.EffectDef.ReturnSelfToOwnersHand)
            return Source is Permanent returning && context.SourceIsStillThatPermanent(returning)
                ? offered with { Intent = BotIntent.BenefitsOpponent } : null;
        if (frame.Effect is Definitions.EffectDef.ReturnChosenToOwnersHand own)
            return Source is Majik.Core.Cards.ICard chooser && own.HasACandidate(new(context, chooser))
                ? offered with { Intent = BotIntent.BenefitsOpponent } : null;
        return frame.Effect is Definitions.EffectDef.PutCounters put && put.Counter == Counters.CounterType.PlusOnePlusOne
            ? CounterPlacementWorth.Offer(put, context, Source as ICard, offered)
            : offered;
    }

    // Exiling and returning the controller's own permanent only costs them when it is a token (CR 111.7), goes to
    // another player (CR 110.2a), or, with nothing to save it from, loses its +1/+1 counters or has an entry not worth using
    // again; and one entry ability of this kind that answers another could go on for ever (CR 733.2).
    private static bool ReturnGainsNothing(ResolutionContext context, Player controller,
        Definitions.TriggeredAbilityDef frame, Definitions.EffectDef.ExileThenReturn returns)
    {
        if (!ChoosesOnlyOwn(context, controller)) return false;
        var saves = controller.Game?.Services.Stack is { IsEmpty: false };
        foreach (var slot in context.ChosenTargets)
        foreach (var chosen in slot)
        {
            var permanent = (Permanent)chosen;
            if (returns.ComesBackUnder(permanent, controller)
                && (saves || permanent.Counters.Count(Counters.CounterType.PlusOnePlusOne) == 0
                    && (controller.Game is not { } game || EntryReturnPolicy.WorthEnteringAgain(permanent, controller, game.Players)))
                && !(EntryReturnPolicy.ReturnsAsItEnters(frame) && EntryReturnPolicy.ReturnsAsItEnters(permanent)))
                return false;
        }
        return true;
    }

    private static bool TurnChangeHurtsTheController(
        ResolutionContext context, Player controller, Definitions.EffectDef effect)
    {
        foreach (var slot in context.ChosenTargets)
        foreach (var chosen in slot)
            if (Players.Agents.TurnChangePolicy.WorthOfATrade(effect, chosen, controller) is < 1) return true;
        var first = effect is Definitions.EffectDef.Sequence sequence ? sequence.Steps[0] : effect;
        if (first is not (Definitions.EffectDef.ModifyPt or Definitions.EffectDef.GrantKeywords)
            || first.DescribeRecipientChange() is not { Who: Definitions.Affected.Target } change) return false;
        if (!change.Helps) return ChoosesOnlyOwn(context, controller);
        var combat = Majik.Core.Combat.CombatStatus.Of(controller);
        foreach (var slot in context.ChosenTargets)
        foreach (var chosen in slot)
        {
            if (chosen is Permanent attacker && attacker.Controller?.Id != controller.Id
                && combat?.DefendingPlayerOf(attacker)?.Id == controller.Id)
                return true;
        }
        return false;
    }

    // CR 704.5j: one of the two goes to the graveyard at once, so a bot gains nothing; two that return an artifact as they
    // enter would bring each other back for ever (CR 733.2).
    private static bool ReturnsOnlySecondLegends(ResolutionContext context, Player controller)
    {
        var any = false;
        foreach (var slot in context.ChosenTargets)
        foreach (var chosen in slot)
        {
            if (chosen is not Majik.Core.Cards.ICard card || !LegendRulePolicy.WouldBeASecond(card, controller)) return false;
            any = true;
        }
        return any;
    }

    private static bool ChoosesOnlyOwn(ResolutionContext context, Player controller)
    {
        var any = false;
        foreach (var slot in context.ChosenTargets)
        foreach (var chosen in slot)
        {
            if (chosen is not Permanent permanent || permanent.Controller?.Id != controller.Id) return false;
            any = true;
        }
        return any;
    }

    /// <summary>
    /// #4130 / CR 603.3 — the targets, modes and damage division are chosen
    /// anew each time the ability is put on the stack; once it has resolved
    /// none of them may be read by a later firing.
    /// </summary>
    private void ForgetChoices(bool forGameCopy = false)
    {
        // Keep an already empty holder. A copied registration with an earlier firing's choices
        // needs its own empty holder when we discard those choices (#6048, CR 603.3d).
        if (_held.Slots.Count != 0)
            _held = forGameCopy ? new HeldTargets([]) : HeldTargets.None;
        AnnouncedTargetCeilings = null;
        _chosenModes = null;
        if (_modalState is ModalStackState state) state.Trace = null;
        TargetSeats = null;
        _chosenDamageDivision = null;
        // The stack object the firing held is not kept past it: a game copy would copy it.
        // The bots' chain of choices stays: this ability may have triggered again as it resolved (CR 603.3), the next
        // firing sets its own, and the chain holds nothing of the game.
        Firing = Firing with { TargetingEntry = null, CastSpell = null };
        // CR 603.3a — the firing is over: until the ability triggers again its
        // controller is its source's (a stolen permanent given back).
        ControllerWhenTriggered = null;
    }

    private (HeldTargets Targets, TargetSeatLayout? Seats, IReadOnlyList<int>? Modes,
        IReadOnlyList<Game.DamageAllocation>? Division, TriggerFiring Firing,
        (ObjectRef? Object, Player? Controller) Stamp) Lend(
        HeldTargets targets, TargetSeatLayout? seats, IReadOnlyList<int>? modes,
        IReadOnlyList<Game.DamageAllocation>? division, TriggerFiring firing,
        (ObjectRef? Object, Player? Controller) stamp)
    {
        // The source stamp too (#4179): an effect that reads the registered
        // ability (ExileUntilSourceLeaves.CanExile) sees the resolving firing's.
        var mine = (_held, TargetSeats, _chosenModes, _chosenDamageDivision, Firing, (SourceObject, ControllerWhenTriggered));
        (SourceObject, ControllerWhenTriggered) = stamp;
        _held = targets;
        TargetSeats = seats;
        _chosenModes = modes;
        _chosenDamageDivision = division;
        Firing = firing;
        return mine;
    }
}

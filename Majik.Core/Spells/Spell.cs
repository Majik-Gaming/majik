using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.ValueObjects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Spells;

/// <summary>
/// Represents a spell on the stack.
/// </summary>
public class Spell : ISpell, IHoldsObjects
{
    private ResolutionState _resolutionState;
    private readonly List<ITarget> _targets = new();
    private readonly List<ICost> _costs = new();
    private readonly List<IEffect> _effects = new();

    public Guid Id { get; internal set; }
    public Player Controller { get; }
    public DateTime Timestamp { get; }
    public ICard Card { get; }
    internal SpellProgram? Program { get; set; }
    internal CastReveal? CastReveal { get; set; }
    internal ModalResolution? ModalPlay { get; set; }
    public IReadOnlyList<ITarget> Targets => _targets.AsReadOnly();
    public IReadOnlyList<ICost> Costs => _costs.AsReadOnly();
    public IReadOnlyList<IEffect> Effects => _effects.AsReadOnly();
    public bool IsResolving => _resolutionState.IsResolving;

    /// <summary>
    /// The spell's CURRENT targets (CR 601.2c, 115.7), flattened in
    /// announcement order: target slots in order, then each slot's picks. This
    /// is the one representation every reader and writer uses: the cast flow
    /// fills it (<see cref="SetCastTargets"/>), redirect effects rewrite it
    /// (Spellskite, Misdirection, Deflecting Swat … CR 115.7), the CR 608.2b
    /// recheck reads it, and resolution builds the effects from it
    /// (<see cref="ResolveAsync"/>). Copies fill it directly.
    /// <para>CR 400.7 — each target is held as the object it was when it became
    /// this spell's target (<see cref="HeldTarget"/>), whoever wrote it: a card
    /// that has changed zones since, even back to the same zone, is a new
    /// object and no longer the spell's target.</para>
    /// </summary>
    public IList<object> ChosenTargets => _chosen;

    // CR 115.9b–c: a cast watcher needs the target's identity and current object, without checking its legality again.
    internal HeldTarget AnnouncedTargetAt(int index) => _chosen.Held(index);

    private readonly HeldTargetList _chosen = new();

    // Slot sizes of a cast spell's targets (one per target request), so the
    // flat ChosenTargets can be cut back into the slots its EffectFactory reads.
    private ImmutableArray<int> _slotSizes;
    // The occurrence's target positions. A fork carries its own layout with its held targets.
    internal TargetSeatLayout? TargetSeats { get; set; }
    // Rebuilds the effects for a given set of slots (SpellCastFlow's effect
    // pipeline), and the targets the current effects were built for.
    private SpellEffectBuilder? _rebuildEffects;
    private object[]? _effectsBuiltFor;
    // The live game the spell is resolving in, for the per-request recheck.
    private GameContext? _resolvingIn;

    /// <summary>
    /// CR 601.2c — <see cref="ChosenTargets"/> cut into one slot per target
    /// request, in announcement order (a view: it always reflects redirects).
    /// Null for spells not cast through SpellCastFlow (copies, test spells).
    /// Setting it (tests) replaces <see cref="ChosenTargets"/>.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<object>>? AnnouncedTargets
    {
        get
        {
            if (_slotSizes.IsDefault) return null;
            var slots = new List<IReadOnlyList<object>>(_slotSizes.Length);
            var i = 0;
            foreach (var size in _slotSizes)
            {
                slots.Add(ChosenTargets.Skip(i).Take(size).ToArray());
                i += size;
            }
            return slots;
        }
        internal set => SetCastTargets(value ?? Array.Empty<IReadOnlyList<object>>(), null);
    }

    /// <summary>
    /// CR 601.2c — record the targets announced for this spell: fills
    /// <see cref="ChosenTargets"/> and remembers the slot shape.
    /// <paramref name="rebuildEffects"/> rebuilds the spell's effects for given
    /// slots, starting with the announced targets.
    /// </summary>
    internal void SetCastTargets(
        IReadOnlyList<IReadOnlyList<object>> slots,
        SpellEffectBuilder? rebuildEffects)
    {
        ChosenTargets.Clear();
        foreach (var slot in slots) foreach (var t in slot) ChosenTargets.Add(t);
        _slotSizes = slots.Select(s => s.Count).ToImmutableArray();
        _rebuildEffects = rebuildEffects;
        if (rebuildEffects is not null) BuildEffects(rebuildEffects, slots, ChosenTargets.ToArray());
    }

    /// <summary>Use the destination's spell body at the CR 608.2b target recheck.</summary>
    internal void RestoreCastEffects(SpellEffectBuilder rebuildEffects) => _rebuildEffects = rebuildEffects;

    private GameServices? _pendingServices;
    internal void DeferCastEffects(GameServices services) => _pendingServices = services;

    private void EnsureCastEffects()
    {
        if (_pendingServices is not { } services) return;
        if (Program?.Bind(this, services) != true)
            throw new InvalidOperationException("The captured template no longer binds to its immutable printing.");
        _pendingServices = null;
    }

    /// <summary>
    /// CR 707.10 — a copy has the original's targets, slot shape and target
    /// requests, so the CR 608.2b recheck judges the copy as it does the
    /// original. A copy of a spell cast through SpellCastFlow gets its own
    /// effects, built by the same pipeline as the original's for the copy's
    /// targets and controller (CR 707.10, 707.10c): new targets chosen for the
    /// copy are acted on, and a target illegal as the copy resolves is skipped
    /// (CR 608.2b, through <see cref="SyncEffectsWithTargets"/>). A spell with
    /// no effect pipeline (a test spell) lends the copy its effect list.
    /// </summary>
    internal void CopyTargetsFrom(Spell original)
    {
        DamageDivisionSlot = original.DamageDivisionSlot;
        ChosenDamageDivision = original.ChosenDamageDivision;
        // Each as the object the original's target is (CR 707.10, 400.7).
        _chosen.ReplaceWith(original._chosen.AllHeld);
        _slotSizes = original._slotSizes;
        TargetSeats = original.TargetSeats?.ForCopyOf(Controller);
        // CR 707.10: controller-relative factories must bind with this spell's
        // controller even when the live copy remains in the original game.
        if (Controller.Game is not { } game || Program?.Bind(this, game.Services) != true)
        {
            RetargetRequests = original.RetargetRequests is { } announced && TargetSeats is { } seats
                ? seats.Seat(announced) : original.RetargetRequests;
            _rebuildEffects = original._rebuildEffects;
            _effects.AddRange(original._effects);
        }
        if (_rebuildEffects is not null && !_slotSizes.IsDefault)
            SyncEffectsWithTargets();
    }

    internal int? DamageDivisionSlot { get; set; }

    internal IReadOnlyList<DamageAllocation>? ChosenDamageDivision { get; set; }

    internal HeldTargets HeldTargetsForChange()
    {
        if (_slotSizes.IsDefault)
            return new HeldTargets(_chosen.AllHeld.Select(target => (IReadOnlyList<HeldTarget>)[target]).ToArray());
        var at = 0;
        return new HeldTargets(_slotSizes.Select(size =>
        {
            var slot = _chosen.AllHeld.Skip(at).Take(size).ToArray();
            at += size;
            return (IReadOnlyList<HeldTarget>)slot;
        }).ToArray());
    }

    // CR 608.2b: a follow-up can refer to an original target without affecting it.
    internal ObjectRef? OriginalObjectInSlot(int slot)
    {
        if (_slotSizes.IsDefault || (uint)slot >= (uint)_slotSizes.Length || _slotSizes[slot] != 1) return null;
        var index = 0;
        for (var i = 0; i < slot; i++) index += _slotSizes[i];
        return _chosen.Held(index).Object;
    }

    internal IReadOnlyList<object> CurrentHeldTargets() =>
        _chosen.AllHeld.Select(target => target.Current).OfType<object>().ToArray();

    internal void CommitTargetChange(HeldTargets targets, IReadOnlyList<DamageAllocation>? division)
    {
        _chosen.ReplaceWith(targets.Slots.SelectMany(slot => slot));
        ChosenDamageDivision = division;
        _effectsBuiltFor = null;
    }

    /// <summary>CR 115.7b � change one announced position.</summary>
    public bool TryRedirectTarget(int index, object newTarget, GameContext? game = null)
    {
        ArgumentNullException.ThrowIfNull(newTarget);
        return new TargetChange(this, game).TryReplace(index, newTarget, Controller.Game?.Services.EventBus);
    }

    /// <summary>The target request that governs <see cref="ChosenTargets"/>[<paramref name="index"/>]
    /// (CR 601.2c), when the cast recorded one per slot.</summary>
    public TargetRequest? RequestForTarget(int index)
    {
        if (_slotSizes.IsDefault || RetargetRequests is not { } reqs || reqs.Count != _slotSizes.Length) return null;
        var at = 0;
        for (var slot = 0; slot < _slotSizes.Length; slot++)
        {
            at += _slotSizes[slot];
            if (index < at) return reqs[slot];
        }
        return null;
    }

    /// <summary>
    /// CR 608.2b — whether the target at <paramref name="index"/> of
    /// <see cref="ChosenTargets"/> is still legal.
    /// <para>For every spell, however it was built: CR 400.7 — it is still the
    /// object it was when it became this spell's target (announced, written to
    /// <see cref="ChosenTargets"/>, or changed through <see cref="TargetChange"/>;
    /// <see cref="HeldTarget.Current"/>). A card that has changed zones since is
    /// a new object.</para>
    /// <para>For a spell cast through SpellCastFlow, also #4601 — CR 608.2b /
    /// 115.4: it is still a candidate for its slot's requirement, by the
    /// evaluation the cast offered it from
    /// (<see cref="Majik.Core.Targeting.TargetEvaluator.StillLegal(TargetSpec, HeldTarget, GameContext?, TargetChooser)"/>
    /// on the request's <see cref="TargetRequest.Spec"/>), judged now (with
    /// <paramref name="game"/>, or the game it is resolving in) for the spell's
    /// controller: its filter still picks it out (a rider that stopped holding,
    /// "tapped", "power or toughness 1 or less", "nonblack", "you don't
    /// control", makes it illegal) and the spell can still target it (hexproof,
    /// shroud, protection gained in response).</para>
    /// <para>A slot with no requirement recorded is judged by the first and
    /// targetability alone; a spell built without the cast pipeline (a test's,
    /// with no targets announced) by the first alone.</para>
    /// </summary>
    public bool IsTargetLegal(int index) => IsTargetLegal(index, null);

    /// <inheritdoc cref="IsTargetLegal(int)"/>
    public bool IsTargetLegal(int index, GameContext? game) => LegalTarget(index, game) is not null;

    // CR 608.2b: a forecast sees the same targets as resolution, with each announced position preserved.
    internal IReadOnlyList<object?> LegalTargetsInSlot(int slot, GameContext game, object? recipient = null)
    {
        if (recipient is not null && !_chosen.AllHeld.Any(target => target.Names(recipient))) return [];
        if (_slotSizes.IsDefault)
            return (uint)slot < (uint)_chosen.Count ? [LegalTarget(slot, game)] : [];
        if ((uint)slot >= (uint)_slotSizes.Length || _slotSizes[slot] == 0) return [];
        var start = 0;
        for (var index = 0; index < slot; index++) start += _slotSizes[index];
        var legal = new object?[_slotSizes[slot]];
        for (var index = 0; index < legal.Length; index++) legal[index] = LegalTarget(start + index, game);
        return legal;
    }

    /// <summary>The target at <paramref name="index"/> as the object it is now
    /// (CR 708.8: for a permanent turned face up, another card than the one
    /// chosen), or null when it is illegal (<see cref="IsTargetLegal(int)"/>).</summary>
    private object? LegalTarget(int index, GameContext? game)
    {
        // CR 400.7 — the same object it was when it became a target.
        if (_chosen.Held(index).Current is not { } target) return null;
        if (_slotSizes.IsDefault) return target;

        // #4601 — CR 608.2b: still a candidate for its slot's requirement, by
        // the one evaluation the cast offered it from (TargetEvaluator): its
        // filter (the request's pool or gatherer, or the engine's reading of
        // its phrase with every rider: "tapped", "power 1 or less", "nonblack",
        // "you don't control"), judged now for the spell's controller, and
        // targetable by this spell (CR 115.4: hexproof, shroud, protection).
        var who = new Majik.Core.Targeting.TargetChooser(
            Controller, Card, SourceIsSpell: true,
            X: ChosenX ?? 0) { Self = this };
        game ??= _resolvingIn;
        if (RequestForTarget(index) is { } request)
            return TargetEvaluator.StillLegal(request.Spec, target, game, who)
                && (request.ControlledByRequest is not int by || HasLinkedController(by, target))
                ? target : null;

        // A slot with no requirement recorded (a copy of a spell cast with
        // none): the same object, and targetable by this spell.
        return Majik.Core.Targeting.TargetEvaluator.CanTarget(target, who) ? target : null;
    }

    private bool HasLinkedController(int slot, object target)
    {
        if (slot < 0 || slot >= _slotSizes.Length) return false;
        var offset = 0;
        for (var i = 0; i < slot; i++) offset += _slotSizes[i];
        for (var i = offset; i < offset + _slotSizes[slot]; i++)
            if (TargetEvaluator.ControlsLinkedTarget(_chosen.Held(i), target)) return true;
        return false;
    }

    /// <summary>
    /// CR 115.7 / 608.2b — make the effects act on the spell's current, legal
    /// targets. Effects are built at cast time and hold their targets, so when
    /// a redirect changed <see cref="ChosenTargets"/>, or a target has become
    /// illegal, the effects are rebuilt through the cast's effect pipeline:
    /// from the current targets, with each illegal one replaced by
    /// <see cref="IllegalTarget.Instance"/> (an object no effect acts on: "the
    /// spell doesn't perform any actions on it", CR 608.2b). A spell whose
    /// every target is illegal never gets here (StackResolver counters it).
    /// A copy rebuilds through the original's pipeline for the copy's own
    /// controller (CR 707.10). No-op for spells without a rebuild (test spells).
    /// </summary>
    private object[] SyncEffectsWithTargets()
    {
        EnsureCastEffects(); // Also needed for spells with no targets (CR 608.2).
        var current = new object[ChosenTargets.Count];
        for (var i = 0; i < current.Length; i++)
            current[i] = LegalTarget(i, null) ?? IllegalTarget.Instance;
        if (_rebuildEffects is null || _slotSizes.IsDefault) return current;
        if (_effectsBuiltFor is not null && current.Length == _effectsBuiltFor.Length
            && current.Zip(_effectsBuiltFor).All(p => ReferenceEquals(p.First, p.Second)))
            return current;

        var slots = new List<IReadOnlyList<object>>(_slotSizes.Length);
        var at = 0;
        foreach (var size in _slotSizes)
        {
            slots.Add(current.Skip(at).Take(size).ToArray());
            at += size;
        }
        BuildEffects(_rebuildEffects, slots, current);
        return current;
    }

    private void BuildEffects(SpellEffectBuilder build, IReadOnlyList<IReadOnlyList<object>> slots, object[] current)
    {
        var rebuilt = build(this, TargetSeats?.Combine(slots) ?? slots);
        _effects.Clear();
        _effects.AddRange(rebuilt);
        _effectsBuiltFor = current;
    }

    /// <summary>
    /// CR 608.2 / CR 716.3d — optional override of the post-resolution
    /// destination zone. Stamped by <see cref="Majik.Core.Game.SpellCastFlow"/>
    /// from <see cref="Majik.Core.Costs.IAlternativeCost.PostResolutionZone"/>
    /// when the cast used an alt-cost that re-routes destination (Adventure
    /// → Exile so a creature card cast as Adventure does not enter the
    /// battlefield). Read by <see cref="Majik.Core.Services.StackResolver"/>
    /// in preference to the printed-type default when non-null.
    /// </summary>
    public ZoneType? PostResolutionZoneOverride { get; set; }

    /// <summary>
    /// CR 601.2h: "no mana was spent to cast this spell": it was cast, and the payment spent no mana (a free cast, or
    /// one paid with life alone). Read from <see cref="ManaSpent"/>, the one record. A copy made on the stack was not
    /// cast (CR 707.10), so it has no answer and is never one.
    /// </summary>
    public bool WasFreeCast => !IsCopy && ManaSpent.IsEmpty;

    /// <summary>
    /// CR 601.2h - the mana spent to cast this spell: the units its
    /// payment spent (<see cref="Majik.Core.Mana.ManaSpent"/>), stamped by the
    /// cast (CR 601.2i) and mirrored onto the card, so the permanent the spell
    /// becomes keeps it (CR 400.7d). The one record: the total, the colours,
    /// and what a payoff reads about the mana are derived from it.
    /// <see cref="Majik.Core.Mana.ManaSpent.None"/> for a hand-built spell, a
    /// spell cast without paying, and a copy (CR 707.10: not cast).
    /// </summary>
    public Majik.Core.Mana.ManaSpent ManaSpent { get; set; } = Majik.Core.Mana.ManaSpent.None;

    /// <summary>
    /// CR 601.2h - "the amount of mana spent to cast this spell": the total of
    /// <see cref="ManaSpent"/>. Life paid for Phyrexian mana (CR 107.4f), tapped
    /// creatures (convoke, CR 702.51) and exiled cards (delve, CR 702.66) are no
    /// mana, so they do not count.
    /// </summary>
    public int TotalManaSpentThisCast => ManaSpent.Total;

    /// <summary>
    /// CR 702.138b — "escaped" runtime sentinel. Stamped <c>true</c> by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> when the cast used an
    /// <see cref="Majik.Core.Costs.EscapeAlternativeCost"/> alt-cost.
    /// Read by downstream gates that branch on "escaped"-ness:
    /// <see cref="Majik.Core.CardData.Factories.UroTitanFactory"/>'s
    /// "sacrifice it unless it escaped" trigger is the canonical
    /// consumer; future <em>escapes with [counters]</em> wiring
    /// (CR 702.138c) reads the same flag on the resolving spell to gate
    /// the ETB-with-counters replacement.
    ///
    /// Defaults to <c>false</c> so hand-built test spells without an
    /// explicit stamp are treated as normal (non-escape) casts.
    /// </summary>
    public bool WasCastForEscape { get; set; }

    /// <summary>
    /// CR 702.62d / 702.62a — "cast via suspend" runtime sentinel on
    /// the resolving spell. Stamped <c>true</c> by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> when the cast used a
    /// <see cref="Majik.Core.Costs.CastFromExileAlternativeCost"/> whose
    /// <see cref="Majik.Core.Costs.CastFromExileAlternativeCost.IsSuspendCast"/>
    /// flag is set. Read by downstream gates that branch on the
    /// suspend-cast posture; the matching
    /// <see cref="Majik.Core.Cards.Card.WasCastFromSuspend"/> mirror
    /// stamps the underlying card for resolve-body reads.
    ///
    /// Defaults to <c>false</c> so hand-built test spells without an
    /// explicit stamp are treated as non-suspend casts.
    /// </summary>
    public bool WasCastFromSuspend { get; set; }

    /// <summary>
    /// CR 601.2 / CR 113.5 — "cast from hand" runtime sentinel on the
    /// resolving spell. Stamped <c>true</c> by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> when the resolving
    /// spell's source zone (the zone the card was in immediately before
    /// the stack push) was <see cref="Majik.Core.Zones.ZoneType.Hand"/>.
    /// Read by stack-side gates on the "if you cast it from your hand"
    /// branch — Bedlam Reveler's ETB intervening-if is the canonical
    /// consumer; the matching <see cref="Majik.Core.Cards.Card.WasCastFromHand"/>
    /// mirror stamps the underlying card for resolve-body reads after
    /// Stack → Battlefield.
    ///
    /// Defaults to <c>false</c> so hand-built test spells without an
    /// explicit stamp are treated as non-hand casts.
    /// </summary>
    public bool WasCastFromHand { get; set; }

    /// <summary>
    /// CR 601.2 / CR 113.5 — "cast from library" runtime sentinel on the
    /// resolving spell. Stamped <c>true</c> by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> when the resolving
    /// spell's source zone was <see cref="Majik.Core.Zones.ZoneType.Library"/>.
    /// Read by ETB intervening-if clauses that gate on the "if it was cast
    /// from your library" branch — Fblthp, the Lost's ETB is the canonical
    /// consumer; the matching <see cref="Majik.Core.Cards.Card.WasCastFromLibrary"/>
    /// mirror stamps the underlying card for resolve-body reads after
    /// Stack → Battlefield.
    ///
    /// Defaults to <c>false</c> so hand-built test spells without an
    /// explicit stamp are treated as non-library casts.
    /// </summary>
    public bool WasCastFromLibrary { get; set; }

    /// <summary>
    /// CR 601.2 / CR 113.5 — "cast from a graveyard" runtime sentinel on the
    /// resolving spell. Stamped <c>true</c> by
    /// <see cref="Majik.Core.Game.SpellCastFlow"/> when the resolving spell's
    /// source zone (the zone the card was in immediately before the stack
    /// push) was <see cref="Majik.Core.Zones.ZoneType.Graveyard"/> — i.e. the
    /// spell was cast via Flashback / Escape / Disturb / a "you may cast …
    /// from your graveyard" permission (CR 702.34 / 702.138 / 702.143).
    /// Read by graveyard-cast triggers that punish "whenever a player casts a
    /// spell from a graveyard" (Ash Zealot) — the trigger reads it off the
    /// live <see cref="Majik.Core.Domain.DomainEvents.SpellCastEvent"/>'s spell
    /// synchronously, so no <see cref="Majik.Core.Cards.Card"/> mirror is
    /// needed (the read happens at cast time, not after the card resolves).
    ///
    /// Defaults to <c>false</c> so hand-built test spells without an explicit
    /// stamp are treated as non-graveyard casts.
    /// </summary>
    public bool WasCastFromGraveyard { get; set; }

    /// <summary>CR 702.33d. Whether at least one kicker was announced.</summary>
    public bool WasKicked
    {
        get => Kicks.Total > 0;
        set => Kicks = value ? (WasKicked ? Kicks : new(1)) : default;
    }

    /// <summary>CR 702.33d. The total number of kicker payments announced.</summary>
    public int TimesKicked
    {
        get => Kicks.Total;
        set => Kicks = new(value);
    }

    internal KickerChoices Kicks { get; set; }

    /// <summary>CR 118.9, 707.10. The alternative cost the spell was cast for. Kept apart from <see cref="Program"/>,
    /// which a spell paid in a way that can't be announced again (a granted convoke) doesn't have.</summary>
    internal SpellProgram.AlternativeChoice? PaidAlternative { get; init; }

    /// <summary>CR 702.157b, 707.10. Paid charges for each squad ability of this spell.</summary>
    internal ImmutableArray<SquadPayment> SquadPaid { get; init; } = [];

    /// <summary>
    /// CR 701.59 — the opponent who was promised this spell's gift
    /// (Bloomburrow "Gift" mechanic, e.g. Into the Flood Maw).
    /// Stamped by <see cref="Majik.Core.Game.SpellCastFlow"/> when the
    /// caster opts into the cast-time gift promise. Non-null means the
    /// spell was cast with a gift promised; the resolving effect should
    /// branch on the promise (see
    /// <see cref="Majik.Core.Cards.Card.HasGiftPromised"/> mirror flag
    /// for resolve-body reads that don't have the spell handy).
    /// </summary>
    public Player? GiftRecipient { get; set; }

    /// <summary>
    /// CR 101.2, 701.6a. The spell's own ability and any additional
    /// protection granted by effects or paid costs.
    /// </summary>
    public bool CannotBeCountered
    {
        get => IntrinsicallyUncounterable || _grantedCounterProtection;
        set => _grantedCounterProtection = value;
    }

    private bool _grantedCounterProtection;

    // CR 707.2, 707.10. The copied face's ability is copiable. Protection
    // from mana, a one-shot or another object is not.
    internal bool IntrinsicallyUncounterable { get; init; }

    // CR 608.2h, 707.10. Keep the spell's own prohibition with its cast, even after its card leaves the stack.
    internal bool CannotBeCopied { get; init; }

    /// <summary>
    /// CR 707.10 — "a copy of a spell". A copy is itself a spell
    /// placed on the stack (so it is a distinct <see cref="IStackObject"/>),
    /// but it has NO card in any zone — its <see cref="Card"/> is the snapshot
    /// of the copied spell's characteristics shared with the original. When a
    /// copy finishes resolving (or otherwise leaves the stack) it ceases to
    /// exist as a state-based action (CR 707.10c / CR 704.5e): it is NOT moved
    /// to a graveyard / battlefield. <see cref="Majik.Core.Services.StackResolver"/>
    /// reads this flag to skip the post-resolution zone move so a copy never
    /// drags the original card (which is still on the stack or already in
    /// another zone) anywhere — the original is left exactly where it was.
    ///
    /// Constructed by <see cref="Majik.Core.Services.SpellCopier"/>; defaults
    /// to <c>false</c> so a normally-cast spell resolves into a zone as usual.
    /// </summary>
    public bool IsCopy { get; set; }

    internal ImmutableArray<Majik.Core.Costs.PaidObjectCost> PaidObjects { get; set; } = [];

    public int? ChosenX { get; init; }

    internal ValueObjects.ManaCost? CopiedManaValueBasis { get; init; }
    internal bool CopiedSnowSource { get; init; }

    // Rule 707.10f–g. Capture at copy time, while the announced face is still on the stack.
    internal Majik.Core.Effects.CopyEffects.Snapshot? PermanentCopy { get; init; }
    // The existing observation slot also holds the rules values when a consumer
    // retains a cast. Ordinary spells need no additional per-cast storage.
    // Common spells hold their observation directly. Only a recolored spell needs the wrapper.
    private Majik.Core.Events.ICardObservation? _copyObservation;

    internal Majik.Core.Effects.SpellColorState? ColorState
    {
        get => _copyObservation as Majik.Core.Effects.SpellColorState;
        init => _copyObservation = value is null ? CopyObservation : value;
    }

    /// <summary>Gives this spell the colors of <paramref name="state"/> (CR 105.3). Its card answers for it until it leaves
    /// the stack. A copy shares the card with its original, so its colors are on the copy alone (CR 707.2, 707.10).</summary>
    internal void SetColorState(Effects.SpellColorState? state)
    {
        _copyObservation = state is null ? CopyObservation : state;
        if (!IsCopy && Card is Card { Zone: Zones.ZoneType.Stack } card && (SourceObject is not { } cast || cast == card.Ref))
            card.NoteSpellColors(state?.Colors);
    }

    internal Majik.Core.Events.ICardObservation? CopyObservation
    {
        get => ColorState is { } state ? state.Observation : _copyObservation;
        set => _copyObservation = ColorState is { } state ? state with { Observation = value } : value;
    }
    internal SpellCopyValues? RetainedCopyValues => CopyObservation as SpellCopyValues;
    internal Majik.Core.Events.ICardObservation? CopiedAppearance =>
        CopyObservation is SpellCopyValues retained ? retained.Appearance : CopyObservation;

    // CR 109.5, 604.3, 707.10: a source-independent characteristic uses the spell copy's own controller.
    // A number the copied card prints stays null.
    internal (int? Power, int? Toughness)? CopiedLiveSize
    {
        get
        {
            if (PermanentCopy?.Spec.DefinedPowerToughness?.ReadWithoutASource is not { } size) return null;
            var scope = new Majik.Core.Effects.LiveScope(null, Controller, Controller.Game?.Services.Effects);
            return (size.Power is { } power ? Majik.Core.Effects.LiveDefinition.Evaluate(power, scope) : null,
                size.Toughness is { } toughness ? Majik.Core.Effects.LiveDefinition.Evaluate(toughness, scope) : null);
        }
    }

    /// <summary>
    /// CR 702.34a / 702.133a — cast with flashback or jump-start: "exile this
    /// card instead of putting it anywhere else any time it would leave the
    /// stack". Stamped by SpellCastFlow; read by <see cref="SpellStackExit"/>.
    /// </summary>
    public bool ExileWhenLeavesStack { get; set; }

    /// <summary>
    /// CR 702.27a — the buyback cost was paid: as the spell resolves, its card
    /// goes to its owner's hand instead of the graveyard. Only on resolution:
    /// a countered buyback spell goes to the graveyard. Read by
    /// <see cref="SpellStackExit"/>.
    /// </summary>
    public bool ReturnToHandOnResolution { get; set; }

    /// <summary>
    /// CR 707.10a — the per-slot <see cref="Majik.Core.Players.Agents.TargetRequest"/>s
    /// that governed this spell's original target selection (CR 601.2c),
    /// retained on the stack object so a "copy a spell" effect can re-prompt the
    /// copier's controller for NEW targets for the copy ("you may choose new
    /// targets for the copy"). Each request carries the same legal-candidate
    /// pool / target filter the original cast used, so a retargeted
    /// copy is held to the same legality.
    ///
    /// <para>Stamped by <see cref="Majik.Core.Game.SpellCastFlow"/> from the
    /// resolved <see cref="Majik.Core.CardData.Definitions.SpellDefinition.TargetRequests"/>
    /// (and by hand on test spells). Read by
    /// <see cref="Majik.Core.Services.SpellCopier.PushCopyOfTopSpellAsync"/>;
    /// when <c>null</c> / empty (or no live agent is supplied), the copy keeps
    /// the original's chosen targets verbatim — the prior behaviour.</para>
    /// </summary>
    public IReadOnlyList<TargetRequest?>? RetargetRequests
    {
        get { EnsureCastEffects(); return field; }
        set;
    }

    /// <summary>
    /// CR 112.1 / 608.2h — the object the spell is: the card as it was put on the
    /// stack (<see cref="Majik.Core.Stack.Stack.Push"/>). A copy keeps its
    /// original's, whose choices it has (CR 707.10).
    /// </summary>
    public ObjectRef? SourceObject { get; internal set; }

    // The object the spell is, and the objects its targets are.
    IEnumerable<ObjectRef> IHoldsObjects.HeldObjects =>
        (SourceObject is { } held ? _chosen.Objects.Prepend(held) : _chosen.Objects)
            .Concat(PaidObjects.SelectMany(part => part.Objects.Select(paid => paid.Object)));

    /// <summary>This spell's targets in a simulated copy of the game, where
    /// <paramref name="copyOf"/> gives the copy's object for one of this
    /// game's: each is the same object there (CR 400.7).</summary>
    internal void CopyTargetsInto(Spell copy, Func<object, ObjectRef?, object> copyOf, Func<ITarget, ITarget>? copyTarget = null)
    {
        if (copyTarget is not null)
        {
            copy._targets.Clear();
            foreach (var target in _targets) copy._targets.Add(copyTarget(target));
        }
        copy._chosen.CopyFrom(_chosen, copyOf);
        // The shape is fixed at announcement. Redirects rewrite only the held picks.
        copy._slotSizes = _slotSizes;
        copy.TargetSeats = TargetSeats?.CopyForFork();
        copy.DamageDivisionSlot = DamageDivisionSlot;
        if (ChosenDamageDivision is not { } division)
        {
            copy.ChosenDamageDivision = null;
            return;
        }

        // CR 115.3, 115.7, 601.2d. A card can occur in more than one slot, even as different
        // objects after a target change. Each share follows its announced position in the divided slot.
        var start = 0;
        if (DamageDivisionSlot is int slot)
            for (var i = 0; i < slot; i++) start += _slotSizes[i];
        var shares = new DamageAllocation[division.Count];
        for (var i = 0; i < shares.Length; i++)
        {
            var share = division[i];
            var held = _chosen.Held(start + share.TargetSlotPosition);
            shares[i] = share with { Target = copyOf(share.Target, held.Object) };
        }
        copy.ChosenDamageDivision = shares;
    }

    public Spell(ICard card, Player controller, IEnumerable<ITarget>? targets = null, IEnumerable<ICost>? costs = null, IEnumerable<IEffect>? effects = null)
        : this(card, controller, id: null, timestamp: null)
    {
        if (targets != null) _targets.AddRange(targets);
        if (costs != null) _costs.AddRange(costs);
        if (effects != null) _effects.AddRange(effects);
    }

    internal Spell(ICard card, Player controller, Guid? id, DateTime? timestamp)
    {
        if (card == null)
        {
            throw new ArgumentNullException(nameof(card));
        }

        if (controller == null)
        {
            throw new ArgumentNullException(nameof(controller));
        }

        Card = card;
        Controller = controller;
        var abilities = card.Abilities;
        for (int index = 0; index < abilities.Count; index++)
        {
            if (abilities[index] is not KeywordAbility keyword) continue;
            IntrinsicallyUncounterable |= KeywordMarkers.IsUncounterable(keyword);
            CannotBeCopied |= KeywordMarkers.IsUncopiable(keyword);
        }
        // PLAN 08 — per-game deterministic id (portal's `stackId`). Reseeded
        // from the ambient DeterministicIdSource inside a game scope; falls back
        // to Guid.NewGuid() for scope-less direct construction.
        Id = id ?? Majik.Core.Game.DeterministicIdScope.NewId();
        Timestamp = timestamp ?? DateTime.UtcNow;
        _resolutionState = ResolutionState.NotResolving();
    }

    /// <summary>
    /// PLAN 01 — resolve the spell's effects (CR 608) on the async path.
    /// Builds a <see cref="ResolutionContext"/> from this spell's
    /// <see cref="Controller"/> + <see cref="ChosenTargets"/> (wrapped as a
    /// single target group to fit the list-of-lists shape) and the
    /// resolver-supplied <paramref name="agent"/> / <paramref name="game"/> /
    /// <paramref name="ct"/>, then awaits each effect in declaration order.
    /// </summary>
    public async ValueTask ResolveAsync(
        IPlayerAgent? agent,
        GameContext? game,
        CancellationToken ct = default)
    {
        if (_resolutionState.IsResolving)
        {
            throw new InvalidOperationException("Spell is already resolving");
        }

        _resolutionState = ResolutionState.Resolving();

        _resolvingIn = game;
        // CR 608.2b — the targets as the objects they are now; an illegal one
        // is IllegalTarget, which no effect acts on.
        var current = SyncEffectsWithTargets();

        // Spell.ChosenTargets is a flat list (CR 601.2c); present it to the
        // resolution context as a single target group so async effects can
        // read ChosenTargets[0] uniformly with the ability paths.
        var chosen = current.Length > 0
            ? new IReadOnlyList<object>[] { current }
            : Array.Empty<IReadOnlyList<object>>();
        // CR 608 — surface the resolving spell's underlying card so resolution
        // effects can read per-cast state stamped at payment time, most notably
        // the mana-provenance colors-spent ledger (Card.PendingCastColors) that
        // gates Converge (Prismatic Ending / Bring to Light, CR 202.2).
        var rc = ResolutionContext.For(
            Controller, agent, game, chosen, ct, sourceCard: Card)
            with
            {
                SourceObject = SourceObject,
                ResolvingSpellCopy = IsCopy ? this : null,
                ResolvingSpell = this,
                CastDuringControllersMainPhase = !IsCopy && Card is Card actual
                    && actual.WasCastInOwnMainBy(SourceObject, Controller),
                ChosenX = ChosenX,
                PaidObjects = PaidObjects,
            };

        // Resolution logic (Rule 608) — await each effect in order.
        foreach (var effect in _effects)
        {
            await effect.ExecuteAsync(rc).ConfigureAwait(false);
            await rc.AwaitReturnsAsync().ConfigureAwait(false);
        }

        ModalResolutionTrace.Resolved(Controller, ModalPlay);
        _resolutionState = ResolutionState.Resolved(DateTime.UtcNow);
    }

}

/// <summary>
/// Builds a spell's effects for its targets, one list per target slot
/// (CR 601.2c), using the choices and controller of <paramref name="owner"/>.
/// A copy (CR 707.10) gets the spell's own effects only:
/// the card's lifecycle clean-ups (alternative cost, buyback, kicker
/// sentinels) belong to the original, which is still to resolve.
/// </summary>
internal delegate IReadOnlyList<IEffect> SpellEffectBuilder(
    Spell owner, IReadOnlyList<IReadOnlyList<object>> slots);

/// <summary>
/// CR 608.2b — stands in for a target that became illegal when a spell's
/// effects are rebuilt at resolution: it is no card, player or spell, so no
/// effect acts on it ("the spell or ability doesn't perform any actions on it").
/// </summary>
public sealed class IllegalTarget
{
    public static readonly IllegalTarget Instance = new();
    private IllegalTarget() { }
    public override string ToString() => "(illegal target)";
}

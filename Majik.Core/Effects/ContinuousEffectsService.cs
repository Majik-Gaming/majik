using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

// Inputs a mutation can identify precisely. An unclassified mutation invalidates every grant.
[Flags]
internal enum GrantMutation
{
    None = 0,
    Counters = 1,
    Keywords = 2,
    Tapped = 4,
    SpellsCast = 8,
    Entries = 16,
    Hand = 32,
    Life = 64,
    Poison = 128,
    Draws = 256,
    Blessing = 512,
    Monarch = 1024,
    Dungeon = 2048,
    Initiative = 4096,
    All = -1,
}

/// <summary>
/// CR 613 layer-system executor. Cards/combat consult this to get a
/// creature's CURRENT power/toughness/keywords after every continuous
/// effect has been applied in layer order.
///
/// Within each layer/sublayer effects are ordered per CR 613.8: if
/// effect A depends on effect B (applying B first would change A's
/// existence, what it does, or the set of objects it applies to), B
/// applies before A regardless of timestamp. Independent effects use
/// timestamp order; dependency cycles fall back to timestamp order.
/// </summary>
public sealed partial class ContinuousEffectsService
{
    private readonly List<ContinuousEffect> _effects = new();
    private int _staticCombatCharacteristics;
    internal bool HasStaticCombatCharacteristics => _staticCombatCharacteristics != 0;
    private readonly List<ContinuousEffect> _grantEffects = new();
    private List<ContinuousEffect>? _sacrificeRestrictions;
    private List<DefinedStaticEffect>? _staticGoads;
    internal IReadOnlyList<DefinedStaticEffect>? StaticGoads => _staticGoads;
    internal Game.Game? SeatedGame { get; set; }

    private void NoteStaticGoad(ContinuousEffect effect)
    {
        if (effect is not DefinedStaticEffect { Layer: Layer.Rules } source
            || DefinedEffects.RuleOf(source) is not RuleChange.Goad) return;
        if (_staticGoads is not { Count: > 0 }) SeatedGame?.WatchStaticGoads();
        (_staticGoads ??= []).Add(source);
    }

    private void ForgetStaticGoad(ContinuousEffect effect)
    {
        if (effect is DefinedStaticEffect source) _staticGoads?.Remove(source);
    }

    private void NoteSacrificeRestriction(ContinuousEffect effect)
    {
        if (effect.Layer == Layer.Rules && DefinedEffects.RuleOf(effect) is RuleChange.CantBeSacrificed)
            (_sacrificeRestrictions ??= []).Add(effect);
    }

    // CR 509.1b — the restrictions between an attacker and a blocker, kept apart so that the block legality check, which
    // asks once for each pair of every offer, reads only them (and nothing at all when none is in play). Each is kept with what
    // the check needs of it, worked out once as it is registered: the rule, its data, and whether it can apply only to the
    // creature it is anchored to (a printed or this-turn restriction of one creature), which the check tests first.
    private readonly record struct PairRule(ContinuousEffect Effect, IDefinedEffect Data, RuleChange.ForbidsBlock Rule, bool OnItsAnchor);

    private List<PairRule>? _blockPairRules;
    private List<(ContinuousEffect Effect, int Maximum)>? _blockerLimits;
    // CR 508.1c, 509.1b — "can't attack", "can't block" and "can't be blocked", kept apart for the same reason: a
    // declaration asks about each creature and reads only these.
    private readonly record struct PlainCombatRule(ContinuousEffect Effect, IDefinedEffect Data, RuleChange Change, Permanent? Only);

    private List<PlainCombatRule>? _plainCombatRules;

    // Whether a rule can apply only to the creature it is anchored to: a printed or this-turn restriction of one creature.
    private static bool AppliesOnlyToItsAnchor(ContinuousEffect effect, IDefinedEffect data) => data.Anchor is not null && effect switch
    {
        DefinedStaticEffect { Rule.UsesSelector: true } printed => printed.Def.Affects is Targeting.SourceSelector,
        DefinedEffect { Rule: { Which: null } } created => created.Anchor is not null,
        _ => false,
    };

    private void NotePlainCombatRule(ContinuousEffect effect)
    {
        if (effect is not IDefinedEffect data || DefinedEffects.RuleOf(effect) is not { } change
            || change is not (RuleChange.CantAttack or RuleChange.CantBlock or RuleChange.CantBeBlocked)) return;
        (_plainCombatRules ??= []).Add(new(effect, data, change, AppliesOnlyToItsAnchor(effect, data) ? data.Anchor : null));
    }

    private void ForgetPlainCombatRule(ContinuousEffect effect)
    {
        if (_plainCombatRules is not { } rules) return;
        for (var i = 0; i < rules.Count; i++)
            if (ReferenceEquals(rules[i].Effect, effect))
            {
                rules.RemoveAt(i);
                return;
            }
    }

    private void NoteBlockRule(ContinuousEffect effect)
    {
        if (effect.Layer != Layer.Rules || effect is not IDefinedEffect data) return;
        switch (DefinedEffects.RuleOf(effect))
        {
            case RuleChange.RequireBlock requirement:
                NoteBlockRequirement(effect, data, requirement);
                break;
            case RuleChange.ForbidsBlock rule:
                (_blockPairRules ??= []).Add(new(effect, data, rule, AppliesOnlyToItsAnchor(effect, data)));
                break;
            case RuleChange.MaxBlockers limit:
                (_blockerLimits ??= []).Add((effect, limit.Count));
                break;
        }
    }

    private void ForgetBlockRule(ContinuousEffect effect)
    {
        ForgetBlockRequirement(effect);
        if (_blockerLimits is { } limits)
            for (var i = 0; i < limits.Count; i++)
                if (ReferenceEquals(limits[i].Effect, effect))
                {
                    limits.RemoveAt(i);
                    break;
                }
        if (_blockPairRules is not { } rules) return;
        for (var i = 0; i < rules.Count; i++)
            if (ReferenceEquals(rules[i].Effect, effect))
            {
                rules.RemoveAt(i);
                return;
            }
    }

    private readonly record struct AttackPairRule(ContinuousEffect Effect, IDefinedEffect Data, RuleChange.ForbidsAttack Rule,
        bool OnItsAnchor, bool ReadsPlayer);

    private List<AttackPairRule>? _attackPairRules;
    private List<ContinuousEffect>? _defenderPermissions;
    private List<ContinuousEffect>? _assignsByToughness;
    // CR 508.1d — "attacks that player this combat if able", by creature, so a creature with none costs one look-up.
    private Dictionary<Permanent, List<ContinuousEffect>>? _directedAttacks;
    private List<ContinuousEffect>? _mustAttackRules;

    private void NoteAttackRule(ContinuousEffect effect)
    {
        if (effect.Layer != Layer.Rules || effect is not IDefinedEffect data) return;
        switch (DefinedEffects.RuleOf(effect))
        {
            case RuleChange.ForbidsAttack rule:
                (_attackPairRules ??= []).Add(new(effect, data, rule,
                    data.Def.Affects is Targeting.SourceSelector && data.Anchor is not null,
                    LiveDefinition.ReadsDefendingPlayer(rule.When)));
                break;
            case RuleChange.AttacksAsThoughNoDefender:
                (_defenderPermissions ??= []).Add(effect);
                break;
            case RuleChange.AssignsByToughness:
                (_assignsByToughness ??= []).Add(effect);
                break;
            case RuleChange.MustAttack:
                (_mustAttackRules ??= []).Add(effect);
                break;
            case RuleChange.MustAttackPlayer when data.Anchor is { } anchor:
                _directedAttacks ??= new(ReferenceEqualityComparer.Instance);
                if (!_directedAttacks.TryGetValue(anchor, out var list)) _directedAttacks.Add(anchor, list = []);
                list.Add(effect);
                break;
        }
    }

    /// <summary>CR 508.1d, 611.3a, 613.11 — one requirement per live rule that selects this creature.</summary>
    internal int UndirectedAttacksObeyed(Permanent creature)
    {
        if (_mustAttackRules is not { Count: > 0 } rules) return 0;
        var total = 0;
        foreach (var effect in rules)
            if (IsInForce(effect) && DefinedEffects.PicksAtDeclaration(effect, this, creature)) total++;
        return total;
    }

    /// <summary>CR 508.1d — whether <paramref name="creature"/> may have a requirement to attack a named player.</summary>
    internal bool HasDirectedAttack(Permanent creature) =>
        _directedAttacks is { Count: > 0 } && _directedAttacks.ContainsKey(creature);

    /// <summary>CR 508.1b, 508.1d — how many requirements to attack a named player <paramref name="creature"/> obeys by
    /// attacking <paramref name="defender"/>. Attacking that player's planeswalker or a battle obeys none.</summary>
    internal int DirectedAttacksObeyed(Permanent creature, object defender)
    {
        if (_directedAttacks is not { Count: > 0 } || defender is not Players.Player player
            || !_directedAttacks.TryGetValue(creature, out var effects)) return 0;
        var total = 0;
        foreach (var effect in effects)
            // CR 400.7 — one the creature has left is over, pruned or not.
            if (DefinedEffects.RuleOf(effect) is RuleChange.MustAttackPlayer rule && rule.Who.Id == player.Id
                && !effect.TrackedObjectGone())
                total++;
        return total;
    }

    /// <summary>CR 500.5a, 511.2 — the combat phase has ended.</summary>
    internal void ExpireEndOfCombat()
    {
        foreach (var effect in _effects)
        {
            if (!EndsWithCombat(effect)) continue;
            Drop(EndsWithCombat);
            return;
        }

        static bool EndsWithCombat(ContinuousEffect effect) =>
            effect is DefinedEffect defined && defined.Def.Duration == DurationDef.UntilEndOfCombat;
    }

    private void ForgetAttackRule(ContinuousEffect effect)
    {
        if (_directedAttacks is { Count: > 0 } && effect is IDefinedEffect { Anchor: { } anchor }
            && _directedAttacks.TryGetValue(anchor, out var directed) && directed.Remove(effect) && directed.Count == 0)
            _directedAttacks.Remove(anchor);
        _defenderPermissions?.Remove(effect);
        _assignsByToughness?.Remove(effect);
        _mustAttackRules?.Remove(effect);
        if (_attackPairRules is not { } rules) return;
        for (var i = 0; i < rules.Count; i++)
            if (ReferenceEquals(rules[i].Effect, effect))
            {
                rules.RemoveAt(i);
                return;
            }
    }
    private GrantMutation _grantInputs = GrantMutation.All;
    private HashSet<Permanent>? _desiredBearers;

    /// <summary>Registered continuous effects (the card-build double-registration
    /// guard compares counts, #3654 stage 1).</summary>
    public int EffectCount => _effects.Count;

    internal EntryWork? EntryWork { get; set; }

    private sealed record EntryProjection(ZoneMoveIntent Move, ReplacementBus Bus, long Registrations,
        long Generation, bool Local, ChoiceSlots? Choices, ObjectCharacteristics Value);

    private EntryProjection? _entryProjection;
    internal Majik.Core.Layers.Legacy.LegacyBoard.EntryBoard? EntryBoard { get; set; }

    internal bool TryReadEntry(ZoneMoveIntent move, ReplacementBus bus, bool local, out ObjectCharacteristics? value)
    {
        // A replacement can return a revised move or change the game. Both invalidate
        // the projected object. Entries in a simultaneous batch each have their own move.
        // CR 614.12. A choice made as the object enters stands on the object: the move stays as it was.
        if (_entryProjection is { } seen && ReferenceEquals(seen.Move, move) && ReferenceEquals(seen.Bus, bus)
            && seen.Registrations == bus.RegistrationVersion && seen.Generation == Generation && seen.Local == local
            && seen.Choices == (move.Card as Card)?.ChoicesMade)
        {
            value = seen.Value;
            return true;
        }
        value = null;
        return false;
    }

    internal void RememberEntry(ZoneMoveIntent move, ReplacementBus bus, bool local, ObjectCharacteristics value) =>
        _entryProjection = new(move, bus, bus.RegistrationVersion, Generation, local, (move.Card as Card)?.ChoicesMade?.Copy(), value);

    // -----------------------------------------------------------------------
    // CR 613 layer-pipeline memoization.
    //
    // INVARIANT: the cache key is (generation, Permanent) ONLY — it is NEVER
    // keyed or invalidated by effect type. Any mutation that can change ANY
    // permanent's computed characteristics bumps the single global
    // _generation counter, which invalidates the whole cache at once. This is
    // what makes new effect classes auto-covered: an author adding a brand-new
    // ContinuousEffect subclass need only route its registration through
    // Register/Unregister (or whatever mutator already bumps generation) and
    // the cache stays correct with zero per-type plumbing.
    //
    // The cached value is the LAYERED result only. The cheap Layer-7c counter
    // arithmetic (CR 122.1g) is deliberately EXCLUDED from the cache and
    // re-applied on every Compute after the cache lookup, so counter changes
    // (CounterCollection mutation) never need to bump generation.
    // -----------------------------------------------------------------------
    private long _generation;
    private int _orderedTypeEffects;
    private (long Generation, Majik.Core.Layers.Legacy.LiveTypeLayer? Result) _typeLayer;
    private (long Generation, bool Result) _typeCollision = (-1, false);
    private bool _readingTypeLayer;

    /// <summary>How many ordered type-layer passes over the battlefield have run.</summary>
    internal int TypePasses { get; private set; }
    private Dictionary<Permanent, (long gen, PermanentCharacteristics chars)> _cache
        = new(ReferenceEqualityComparer.Instance);

    // -----------------------------------------------------------------------
    // Scalar (Power, Toughness) hot-path cache.
    //
    // Creature.GetPower() and GetToughness() are SEPARATE Compute calls, and
    // both StateSnapshotter and the SBA fixed-point loop read each per creature
    // many times per pass. Serving those through the full Compute() — even on a
    // cache HIT — allocated a fresh CloneLayered() (a PermanentCharacteristics
    // plus four HashSets) just to read two ints back off it.
    //
    // This parallel cache stores the FINAL scalar P/T (the layered result with
    // the Layer-7c counter postlude already folded in), keyed by the SAME
    // generation as the layered cache. A hit returns two ints with ZERO heap
    // allocation and never touches a HashSet. Invalidation is identical to the
    // layered cache: any mutation that can change computed P/T bumps
    // _generation, and counter mutations also bump it
    // (CounterCollection.InvalidateCharacteristics → BumpGeneration), so a generation match is
    // sufficient to serve the cached scalars — counter delta included — without
    // recomputing. Entries are dropped alongside the layered cache in Clear /
    // Prune / ExpireEndOfTurn so the two never diverge.
    // -----------------------------------------------------------------------
    private Dictionary<Permanent, (long gen, int power, int toughness)> _ptCache
        = new(ReferenceEqualityComparer.Instance);

    private readonly IEventBus? _eventBus;

    public ContinuousEffectsService()
    {
    }

    /// <summary>
    /// Wire the service to the engine <see cref="IEventBus"/> so the
    /// memoization cache stays fresh against external characteristic-defining
    /// inputs. CDAs like Tarmogoyf (graveyard card-type count), Death's
    /// Shadow (controller's life total), and Master of Etherium (artifact
    /// count) read game state that changes WITHOUT touching <c>_effects</c>;
    /// those changes surface as <see cref="CardMovedEvent"/> /
    /// <see cref="LifeChangedEvent"/> / <see cref="CounterAddedEvent"/>
    /// (control changes also ride <see cref="CardMovedEvent"/>). We bump the
    /// global generation on every event — conservative but always correct, and
    /// the P/T-read multipliers (combat damage, the SBA fixed-point loop,
    /// StateSnapshotter) still issue many cached Compute calls between events.
    /// </summary>
    public ContinuousEffectsService(IEventBus eventBus)
    {
        _eventBus = eventBus ?? throw new ArgumentNullException(nameof(eventBus));
        _eventBus.SubscribeAll(OnBusEvent);
    }

    /// <summary>
    /// The engine <see cref="IEventBus"/> this service was wired to, or null
    /// when constructed without one. Exposed so a factory routed through the
    /// production effects-aware overload (<c>Create(Player,
    /// ContinuousEffectsService)</c>) can reach the live bus to drive a
    /// bus-lifecycle static (e.g. <see
    /// cref="LibraryTopPlayStaticEffect"/>'s battlefield enter/leave grant)
    /// without a separately-threaded bus parameter the source-generated
    /// dispatch doesn't supply.
    /// </summary>
    public IEventBus? EventBus => _eventBus;

    /// <summary>
    /// CR 500.1 / 502.1 — the game's current active player (the player whose
    /// turn it is). Set at the turn boundary so a factory routed through the effects-aware
    /// overload (<c>Create(Player, ContinuousEffectsService)</c>) can build a
    /// "during your turn" conditional static
    /// (<see cref="Majik.Core.Effects.PtEffects.DuringYourTurn"/>, Skophos Reaver) WITHOUT a
    /// separately-threaded turn-state parameter the source-generated dispatch
    /// doesn't supply. The predicate compares this to the source's controller
    /// on every <see cref="Compute(Permanent)"/>.
    ///
    /// <para>Null until the first turn begins (or when the service is built
    /// outside a full game graph — pure card-shape / unit tests, where the
    /// conditional static is simply never registered). Also publicly settable
    /// so a test can drive the "whose turn is it" gate directly.</para>
    /// </summary>
    public Player? ActivePlayer
    {
        get => _activePlayer;
        set
        {
            if (ReferenceEquals(_activePlayer, value)) return;
            _activePlayer = value;
            // Changing whose turn it is can flip a "during your turn"
            // conditional P/T static — invalidate the memoization cache so the
            // next Compute re-evaluates the gate (CR 611.2c).
            BumpGeneration();
        }
    }

    private Player? _activePlayer;

    /// <summary>
    /// CR 500.1 — the live (1-based) turn number. Stamped onto each
    /// effect's <see cref="ContinuousEffect.CreatedOnTurn"/> at
    /// <see cref="Register"/> time so
    /// <see cref="ExpireAtControllersNextTurnStart"/> can distinguish a same-turn
    /// registration from a prior-turn one. Zero before the first turn begins.
    /// Also publicly settable so a test can drive the gate directly.
    /// </summary>
    public int CurrentTurnNumber
    {
        get => _currentTurnNumber;
        set => _currentTurnNumber = value;
    }

    private int _currentTurnNumber;

    internal void BeginTurn(Player activePlayer, int turnNumber)
    {
        // Stamp the turn before expiry can publish removals or run teardown callbacks.
        SetTurn(activePlayer, turnNumber);
        if (!ExpireAtControllersNextTurnStart(activePlayer, turnNumber)) BumpGeneration();
    }

    private void SetTurn(Player activePlayer, int turnNumber) =>
        (_activePlayer, _currentTurnNumber) = (activePlayer, turnNumber);

    /// <summary>
    /// CR 110.2 / 700.6 / 611.2c — the game's live player roster, supplied by
    /// the production game graph (<c>GameFacade</c> / <c>Game</c>) so a factory
    /// routed through the effects-aware overload (<c>Create(Player,
    /// ContinuousEffectsService)</c>) can build a WHOLE-BATTLEFIELD candidate
    /// gatherer for a controller-scoped group ability-grant
    /// (<see cref="AbilityEffects.PermanentsHave"/>) WITHOUT a separately
    /// threaded players parameter the source-generated dispatch doesn't supply.
    ///
    /// <para>This is what makes the controlled-but-not-owned cross-battlefield
    /// case correct in a real match: a permanent the source's controller
    /// controls but an opponent OWNS (stolen via Threaten / Mindslaver /
    /// Persuasion) lives in the OWNER's battlefield zone collection, so a
    /// gatherer that walks only the controller's own battlefield zone misses
    /// it. With this roster available, the group static enumerates EVERY
    /// player's battlefield and filters by effective <see cref="Permanent.Controller"/>
    /// (<see cref="BattlefieldGroupGatherer.WholeBattlefield"/>), picking up the
    /// stolen permanent and excluding one the controller owns but no longer
    /// controls.</para>
    ///
    /// <para>Null when the service was built outside a full game graph (pure
    /// card-shape / unit tests) — factories then fall back to the controller's
    /// own battlefield zone, the legacy #2322 behaviour.</para>
    /// </summary>
    public Func<IEnumerable<Player>?>? PlayersProvider { get; set; }

    private void OnBusEvent(GameEvent e)
    {
        // CR 603.2. The layer inputs of defined effects do not read the pending queue.
        // Retain the grants across a batch of firings. Handwritten effects can supply their own inputs.
        if (e is TriggeredAbilityTriggeredEvent
            && !_effects.Exists(static effect => effect is not (DefinedStaticEffect or DefinedEffect)
                || DefinedEffects.GrantOf(effect) is { } grant
                    && (grant.While is not null || grant.Candidates is not null || grant.BuiltFrom is not null)))
            return;

        // Any game event can shift an external CDA input (graveyard contents,
        // life totals, control, counts of artifacts/etc.). Bump unconditionally
        // — a spurious bump only costs a recompute, never correctness.

        // CR 500.1 / 502.1 — track the active player so a "during your turn"
        // conditional static (WhileControllersTurnPumpEffect, Skophos Reaver)
        // can read it live without a separately-threaded turn-state parameter.
        if (e is TurnStartedEvent ts)
        {
            if (!ReferenceEquals(_activePlayer, ts.Player) || _currentTurnNumber != ts.TurnNumber)
            {
                SetTurn(ts.Player, ts.TurnNumber);
                BumpGeneration();
            }
        }
        else if (e is CounterAddedEvent added) CountersChanged(added.CounterType);
        else if (e is CountersRemovedEvent removed) CountersChanged(removed.CounterType);
        else if (e is Domain.DomainEvents.PermanentTappedEvent or Domain.DomainEvents.PermanentUntappedEvent)
            BumpGeneration(GrantMutation.Tapped);
        else if (e is SpellCastEvent)
            BumpGeneration(GrantMutation.SpellsCast);
        else if (e is not MonarchChangedEvent)
            BumpGeneration(); // The monarch writer refreshes before publication.

        // ZoneService has already settled conditional durations between
        // departure and arrival matching. Prune other expired registrations
        // once per departure event, including a simultaneous batch (CR 400.7).
        var leftTheBattlefield = e switch
        {
            CardMovedEvent { Simultaneous: not null } => false,
            CardMovedEvent { FromZone: ZoneType.Battlefield } => true,
            CardsMovedTogetherEvent together => LeftTheBattlefield(together.Moves),
            _ => false,
        };
        if (leftTheBattlefield && !_pruning)
        {
            // Re-entrancy guard: OnExpired teardown inside Prune can ripple
            // further events; a single pass per departure is sufficient.
            _pruning = true;
            try { Prune(); }
            finally { _pruning = false; }
        }

        // Other events (for example life changes) can affect layered power.
        if ((_powerDurations != 0 || OnDurationCheckpoint != null)
            && e is not (CardMovedEvent or CardsMovedTogetherEvent)) EndFailedDurations();
    }

    private bool _pruning;

    private static bool LeftTheBattlefield(SimultaneousMoves moves)
    {
        foreach (var moved in moves.Moves)
            if (moved.FromZone == ZoneType.Battlefield) return true;
        return false;
    }

    /// <summary>
    /// Invalidate the whole memoization cache by advancing the global
    /// generation. Called by every mutator that can change a computed
    /// characteristic (see the INVARIANT note on the cache fields).
    /// </summary>
    private long _boardRevision;
    private bool _hadPoolReader;

    internal void BumpGeneration(GrantMutation changed = GrantMutation.All)
    {
        _generation++;
        _boardRevision++;
        _entryProjection = null;
        EntryBoard = null;
        if (changed == GrantMutation.All || (_grantInputs & changed) != 0)
            SyncAbilityGrants(changed);
        if ((_possibleAscend || _attachmentDurations != 0)
            && !_observing && !_syncingAbilityGrants && (t_passes?.Count ?? 0) == 0)
            EndFailedDurations();
        CheckStateTriggers();
    }

    // CR 603.8, 613. Do not sample a trial calculating characteristics or the individual writes
    // inside one simultaneous change. The outer change checks when its last member is written.
    internal void CheckStateTriggers()
    {
        if (_eventBus is EventBus { ZoneTriggers: { HasStateChangeTriggers: true } triggers }
            && _simultaneousDepth == 0 && !_observing && !_syncingAbilityGrants && !_endingConditionalEffects
            && (t_passes?.Count ?? 0) == 0)
            triggers.EvaluateStateChangeTriggers();
    }

    /// <summary>Drops what was computed without refreshing the grants: for a change the caller follows with one
    /// <see cref="SyncAbilityGrants()"/> of its own.</summary>
    internal void Invalidate()
    {
        _generation++;
        _boardRevision++;
        _entryProjection = null;
        EntryBoard = null;
    }

    internal void CountersChanged(Counters.CounterType? kind)
    {
        var changed = GrantMutation.Counters;
        if (_grantEffects.Count != 0 && (_grantInputs & GrantMutation.Keywords) != 0
            && (kind is null || Layers.CounterRules.Keyword(kind) is not null))
            changed |= GrantMutation.Keywords;
        BumpGeneration(changed);
        if (_counterDurations != 0 || OnDurationCheckpoint != null) EndFailedDurations();
    }

    // CR 208.3: a noncreature permanent has no power. Observing the layer
    // answers here cannot materialize abilities while a duration is evaluated.
    internal bool PowerAtMost(Permanent left, Permanent right) => Observe(() =>
        left.IsEffectivelyCreature() && right.IsEffectivelyCreature()
        && left.GetEffectivePower() <= right.GetEffectivePower());

    private void EndFailedPowerDurations()
    {
        if (_powerDurations != 0) EndFailedDurations();
    }

    internal void PoolChanged()
    {
        if (!_hadPoolReader) return;
        _generation++;
        SyncAbilityGrants();
        if (_possibleAscend) EndFailedDurations();
    }

    internal long? ManaReaderRevision => _hadPoolReader && _effects.Any(e =>
        e is IDefinedEffect { Def.ManaRead.ReadsPool: true } && e.IsActive()) ? _boardRevision : null;

    /// <summary>The cache generation: it moves with every invalidation, so a
    /// watcher knows whether any answer can have changed since it last asked.</summary>
    internal long Generation => _generation;

    /// <summary>Set inside <see cref="Observe"/>.</summary>
    private bool _observing;

    /// <summary>
    /// Runs <paramref name="read"/> so that it leaves no trace on the game, for
    /// a watcher that must not change what it watches (the shadow of structural
    /// step 6.5, #4587). The reads inside get fresh answers from caches of their
    /// own, which are thrown away: the game's caches are neither read nor
    /// written. Ability grants are not reconciled (their abilities are on the
    /// bearers as the game last left them) and a re-entered pass is not
    /// reported, so the game's own report of it is not used up.
    /// </summary>
    internal T Observe<T>(Func<T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (_observing) return read();
        var generation = _generation;
        using var caches = IsolateReadCaches();
        _observing = true;
        try { return read(); }
        finally
        {
            _observing = false;
            _generation = generation;
        }
    }

    /// <summary>Give a synchronous projection its own layer caches. Neither
    /// the live view nor an enclosing projection shares the answers.</summary>
    internal ReadCaches IsolateReadCaches() => new(this);

    internal readonly struct ReadCaches : IDisposable
    {
        private readonly ContinuousEffectsService _service;
        private readonly Dictionary<Permanent, (long gen, PermanentCharacteristics chars)> _layered;
        private readonly Dictionary<Permanent, (long gen, int power, int toughness)> _powerToughness;
        private readonly Dictionary<Permanent, (long gen, IReadOnlySet<CardType> types, IReadOnlySet<CardSubtype> subtypes, IReadOnlySet<CardSupertype> supertypes)> _types;
        private readonly (long Generation, Majik.Core.Layers.Legacy.LiveTypeLayer? Result) _typeLayer;
        private readonly (long Generation, bool Result) _collision;
        private readonly (long Generation, bool Any) _writers;
        private readonly Dictionary<Permanent, (long gen, bool lost)>? _lost;
        private readonly (long Generation, Dictionary<(Layers.Quantity Quantity, Player? You), int>? Values) _counts;
        private readonly (long Generation, Permanent? Of, IReadOnlySet<Majik.Core.ValueObjects.ManaColor>? Values) _colors;
        private readonly (long Generation, Permanent? Of, IReadOnlySet<string>? Values) _keywords;
        private readonly (long Generation, Dictionary<(Player Player, CardType Type), int>? Counts,
            Dictionary<Player, int>? LargestKinds, Dictionary<ObjectFilter.DeclarationBattlefieldCount, bool>? Battlefield,
            Dictionary<(Player You, ObjectFilter Matching, int Cap), int>? ControlledTypes)
            _declarations;
        private readonly PlayerGuardMemo? _playerGuards;
        private readonly EntryProjection? _entry;
        private readonly Majik.Core.Layers.Legacy.LegacyBoard.EntryBoard? _entryBoard;
        private readonly (long Generation, bool Any) _shieldCounters;
        private readonly (long Generation, Dictionary<Player, bool>? Answers) _flashback;

        internal ReadCaches(ContinuousEffectsService service)
        {
            _service = service;
            (_layered, _powerToughness, _types, _typeLayer) =
                (service._cache, service._ptCache, service._typesCache, service._typeLayer);
            (_collision, service._typeCollision) = (service._typeCollision, (-1, false));
            (_writers, service._typeWriters) = (service._typeWriters, (-1, false));
            (_lost, service._lostCache) = (service._lostCache, null);
            (_counts, service._sharedCounts) = (service._sharedCounts, default);
            (_colors, service._passColors) = (service._passColors, default);
            (_keywords, service._passKeywords) = (service._passKeywords, default);
            // A projection can change types, player predicates or attached ability receipts without changing the generation.
            (_declarations, service._declarationCounts) = (service._declarationCounts, default);
            (_playerGuards, service._playerGuards) = (service._playerGuards, null);
            (_entry, service._entryProjection) = (service._entryProjection, null);
            (_entryBoard, service.EntryBoard) = (service.EntryBoard, null);
            (_shieldCounters, service._shieldCounters) = (service._shieldCounters, (-1, false));
            (_flashback, service._effectiveFlashbackGrants) = (service._effectiveFlashbackGrants, (-1, null));
            service._cache = new(ReferenceEqualityComparer.Instance);
            service._ptCache = new(ReferenceEqualityComparer.Instance);
            service._typesCache = new(ReferenceEqualityComparer.Instance);
            service._typeLayer = default;
        }

        public void Dispose()
        {
            (_service._cache, _service._ptCache, _service._typesCache, _service._typeLayer, _service._lostCache, _service._sharedCounts) =
                (_layered, _powerToughness, _types, _typeLayer, _lost, _counts);
            (_service._passColors, _service._passKeywords) = (_colors, _keywords);
            (_service._declarationCounts, _service._playerGuards, _service._shieldCounters, _service._effectiveFlashbackGrants) =
                (_declarations, _playerGuards, _shieldCounters, _flashback);
            _service._typeCollision = _collision;
            _service._typeWriters = _writers;
            _service._entryProjection = _entry;
            _service.EntryBoard = _entryBoard;
        }
    }

    /// <summary>
    /// CR 613 — full invalidate (mirror of <c>TriggerManager.Clear</c>).
    /// Drops every cache entry and advances the generation. Safe to call at
    /// any reset boundary.
    /// </summary>
    public void Clear()
    {
        _cache.Clear();
        _ptCache.Clear();
        _typesCache.Clear();
        _typeLayer = default;
        _typeCollision = (-1, false);
        _typeWriters = (-1, false);
        _lostCache = null;
        _sharedCounts = default;
        _passColors = default;
        _passKeywords = default;
        _declarationCounts = default;
        _playerGuards = null;
        _shieldCounters = (-1, false);
        _effectiveFlashbackGrants = (-1, null);
        BumpGeneration();
    }

    /// <summary>
    /// Sim-only: the list of currently-registered effects.  Exposed so the
    /// <see cref="Majik.Core.Simulation.GameStateCloner"/> can walk the live effects
    /// and re-register sim-cloneable ones on a fresh service for the sandbox.
    /// </summary>
    internal IReadOnlyList<ContinuousEffect> RegisteredEffects => _effects;

    // Most games never register a copy effect. They can answer layer-one type
    // queries without searching every continuous effect for each permanent.
    internal bool HasRegisteredCopyEffect { get; private set; }
    private int _bloodthirstGrants;
    internal bool HasRegisteredBloodthirstGrant => _bloodthirstGrants > 0;
    private int _unleashGrants;
    internal bool HasRegisteredUnleashGrant => _unleashGrants > 0;
    private int _riotGrants;
    internal bool HasRegisteredRiotGrant => _riotGrants > 0;

    internal bool EntryAbilitiesReadCounters()
    {
        foreach (var effect in EffectsWithoutSnapshots)
        {
            if (!effect.ChangesCharacteristics) continue;
            if (effect is not IDefinedEffect data) return true;
            if (effect.Layer == Layer.Abilities
                && (AbilityGrant.ReadsSelector(data.Def.Affects) & GrantMutation.Counters) != 0)
                return true;
        }
        return false;
    }

    // A battlefield callback may create its static effect on entry, change of control or restoration.
    // Rule 613.7a: each registration inherits the original granting effect's timestamp.
    private CopyGifts? _registeringCopy;

    internal Action RegisterFromCopy(CopyGifts copy, Func<Action> register)
    {
        var previous = _registeringCopy;
        _registeringCopy = copy;
        try { return register(); }
        finally { _registeringCopy = previous; }
    }

    private int _conditionalEffects;
    // Only effects with this duration need to observe control between characteristic reads.
    private List<DefinedEffect>? _controlDurations;

    internal void NoteControlChange(Permanent card)
    {
        if (_controlDurations is null) return;
        foreach (var effect in _controlDurations)
            effect.NoteControlChange(card);
    }
    private int _powerDurations;
    private int _counterDurations;
    private int _attachmentDurations;
    private int _simultaneousDepth;
    internal Action? OnDurationCheckpoint { get; set; }

    /// <summary>Rule 611.2b. The member writes of one rules event share a duration checkpoint.
    /// A nested write joins its enclosing change. Each successive instruction opens its own.</summary>
    internal SimultaneousChange ChangeTogether()
    {
        _simultaneousDepth++;
        return new(this);
    }

    internal readonly struct SimultaneousChange(ContinuousEffectsService service) : IDisposable
    {
        public void Dispose()
        {
            if (--service._simultaneousDepth != 0) return;
            if (service._startingTogether != null) service.StartGroup();
            if (service._conditionalEffects != 0 || service._matchAfterDurations != null
                || service.OnDurationCheckpoint != null || service._possibleAscend) service.EndFailedDurations();
            service.CheckStateTriggers();
        }
    }

    private bool _endingConditionalEffects;
    private Action? _matchAfterDurations;

    // CR 603.10. Only recognition waits. Replacements, registrations and the
    // event bus continue to run while the instruction writes its members.
    internal bool WaitForDurations(TriggerManager triggers)
    {
        if (_simultaneousDepth == 0 && !_endingConditionalEffects) return false;
        if (_conditionalEffects == 0 && _matchAfterDurations is null && !_endingConditionalEffects
            && OnDurationCheckpoint is null && !_possibleAscend) return false;
        _matchAfterDurations ??= triggers.MatchAfterDurations;
        return true;
    }

    private List<ContinuousEffect>? _untapRules;

    private void NoteUntapRule(ContinuousEffect effect)
    {
        if (DefinedEffects.RuleOf(effect) is RuleChange.CantUntapDuringStep) (_untapRules ??= []).Add(effect);
    }

    // CR 502.3, 613.11. The active player's tapped permanents are checked before the count
    // caps. Like the selector, the exception sees settled characteristics. Only its "you"
    // changes from the source's controller to the player whose step it is.
    internal bool PreventsUntapDuringStep(Permanent target)
    {
        if (_untapRules is not { Count: > 0 }) return false;
        foreach (var effect in _untapRules)
        {
            if (!IsInForce(effect) || !DefinedEffects.PicksAtDeclaration(effect, this, target)) continue;
            if (DefinedEffects.RuleOf(effect) is not RuleChange.CantUntapDuringStep { When: { } when }) return true;
            // CR 726.5. Even a negated monarch condition is inactive without a monarch.
            if (when is ObjectFilter.Not { A: ObjectFilter.YouHoldTheCrown } && target.Controller?.Game?.Monarch is null)
                continue;
            if (LiveDefinition.Matches(when, new LiveScope(((IDefinedEffect)effect).Anchor, target.Controller, this)
                { AtDeclaration = true }, target)) return true;
        }
        return false;
    }

    /// <summary>CR 611.2b: settle after a real change, before priority or SBAs.
    /// A control teardown can make more durations fail.</summary>
    internal void EndFailedDurations()
    {
        if (_simultaneousDepth != 0 || _endingConditionalEffects) return;
        if (_conditionalEffects == 0 && _matchAfterDurations == null && OnDurationCheckpoint is null && !_possibleAscend) return;
        _endingConditionalEffects = true;
        try
        {
            do
            {
                EndConditionalEffects();
            } while (_possibleAscend && SettleAscend());
            OnDurationCheckpoint?.Invoke();
        }
        finally { _endingConditionalEffects = false; }
        if (_matchAfterDurations is { } match)
        {
            _matchAfterDurations = null;
            match();
        }
        CheckStateTriggers();
    }

    private void EndConditionalEffects()
    {
        while (_conditionalEffects != 0)
        {
            // Read the complete board before changing even one effect's applicability.
            // Each nonempty pass removes every failure permanently before the next read.
            List<BoundDuration>? failed = null;
            foreach (var effect in _effects)
                if (effect is DefinedEffect { Condition: { } duration }
                    && (effect.TrackedObjectGone() || !duration.Holds(this)))
                    (failed ??= []).Add(duration);

            if (failed is null) break;
            foreach (var duration in failed) duration.End();
            Drop(static effect => effect is DefinedEffect { Condition.Ended: true });
        }
    }

    private List<(DefinedEffect Effect, ResolutionContext? Resolution)>? _startingTogether;

    // CR 611.2b. The new effects of a group all test whether they can begin on the
    // same board. Applying the first pump cannot decide whether its peers start.
    private void StartGroup()
    {
        _simultaneousDepth++;
        try
        {
            while (_startingTogether is { } pending)
            {
                _startingTogether = null;
                pending.RemoveAll(entry => entry.Effect.TrackedObjectGone() || !entry.Effect.Condition!.CanStart(this, entry.Resolution));
                using var control = TransferTogether(pending.Count > 1 && pending.Exists(entry => entry.Effect.Control is not null));
                foreach (var entry in pending) Install(entry.Effect);
            }
        }
        finally { _simultaneousDepth--; }
    }

    private void CountDuration(BoundDuration duration, int change)
    {
        _conditionalEffects += change;
        if (duration.ReadsPower) _powerDurations += change;
        if (duration.ReadsCounters) _counterDurations += change;
        if (duration.ReadsAttachments) _attachmentDurations += change;
    }

    public void Register(ContinuousEffect effect) => Register(effect, null);

    internal void Register(ContinuousEffect effect, ResolutionContext? resolution)
    {
        if (effect == null) throw new ArgumentNullException(nameof(effect));
        // CR 702.26e. Only a new effect is kept off: an object's own ability, or a copy restored to it, was there before.
        if (effect is not StaticAbilityEffect && effect.ChangesCharacteristics && StandingSource.Current is null
            && effect.TracksPhasedObject()) return;
        if (effect is DefinedEffect { Condition: { } duration } defined)
        {
            if (_simultaneousDepth != 0)
            {
                effect.StampTrackedObjects();
                (_startingTogether ??= []).Add((defined, resolution));
                return;
            }
            // CR 611.2b: a duration that failed before applying does nothing.
            if (!duration.CanStart(this, resolution)) return;
        }
        Install(effect);
    }

    /// <summary>CR 613.2a, 702.26d. The effects a copy effect owns come back with it, also on an object that is phased out.</summary>
    internal void Restore(ContinuousEffect effect) => Install(effect);

    private void Install(ContinuousEffect effect)
    {
        if (_mustAttackRules is { } rules && effect.Layer == Layer.Rules && rules.Contains(effect)) return;
        _registeringCopy?.StampStaticAbility(effect);
        effect.StandingSource ??= StandingSource.Current;
        // Only this effect is that permanent's ability: what its arrival sets off (a grant, a handler) is not.
        using var others = StandingSource.Of(null);
        // CR 611.2a — "until your next turn" lasts past its registration turn.
        effect.CreatedOnTurn = _currentTurnNumber;
        // CR 609.7 — the object whose spell or ability is resolving made it; the
        // origin of the abilities it adds (AbilityOrigin).
        effect.CreatedBy ??= DamageSourceScope.SourceOf(DamageSourceScope.Current) as Majik.Core.Cards.ICard;
        // CR 400.7 / 611.3a — a static ability's effect remembers whether its
        // source was on the battlefield as it was registered (see
        // StaticAbilityEffect.HasEnded).
        if (effect is StaticAbilityEffect staticEffect) staticEffect.NoteRegistered();
        // CR 400.7 / 611.2c — a created effect applies to the objects it
        // tracks as they are now; a zone change makes them new objects.
        effect.StampTrackedObjects();
        // CR 608.2h — and it may ask about its source as it is now.
        effect.NoteSourceObject();
        Add(effect);
        BumpGeneration();
        // CR 613 — log-only surface for the portal action log. Public info
        // (battlefield), no per-viewer masking. Null bus (sim / unit
        // construction) → silently skipped.
        if (_eventBus is not null) PublishEffect(effect, added: true);
        else EndFailedPowerDurations();
    }

    // Puts an effect in the registry with everything the service keeps about it.
    private void Add(ContinuousEffect effect)
    {
        if (effect is DefinedEffect { Condition: { } duration }) CountDuration(duration, 1);
        if (effect is DefinedEffect { EndsOnLossOfControl: true } controlDuration)
            (_controlDurations ??= []).Add(controlDuration);
        if (effect is IDefinedEffect defined && defined.Def.ManaRead.ReadsPool) _hadPoolReader = true;
        _effects.Add(effect);
        IndexControl(effect);
        TrackCopyEffect(effect);
        NotePlayerFactReaders(effect);
        if (StaticCombatPolicy.ReadsDeclaration(effect)) _staticCombatCharacteristics++;
        if (effect is DefinedStaticEffect { NeedsOrderedTypes: true }) _orderedTypeEffects++;
        NoteStaticGoad(effect);
        NoteBlockRule(effect);
        NoteAttackRule(effect);
        NotePlainCombatRule(effect);
        NoteActivationBan(effect);
        NoteSacrificeRestriction(effect);
        NoteUntapRule(effect);
        NoteTriggerCountRule(effect);
        NoteAbilityTaker(effect);
        NoteAscendEffect(effect);
        if (DefinedEffects.GrantOf(effect) is not null) _grantEffects.Add(effect);
        TrackSelfAbilityGrant(effect);
        if (effect.Layer == Layer.Copy) HasRegisteredCopyEffect = true;
        if (BloodthirstReplacement.Grants(effect)) _bloodthirstGrants++;
        if (UnleashReplacement.Grants(effect)) _unleashGrants++;
        if (RiotReplacement.Grants(effect)) _riotGrants++;
        if (effect.Layer == Layer.Text || effect.Layer == Layer.Copy && effect is not DefinedEffect { Copy: not null })
            _hasNameLayerEffect = true;
        effect.OnRegistered(this);
        // CR 613 — an effect's existence/applicability frequently gates on its
        // SOURCE permanent's state (IsActive() ⇒ source on battlefield; "you
        // control" ⇒ source's controller; etc.). Wire the source to this
        // service so its zone/control/tap/counter/ability mutations bump the
        // generation and invalidate the cache. In production every battlefield
        // permanent already carries ActiveEffects; this also covers sources
        // that callers forgot to wire. Never overwrites an existing link.
        if (effect.Source is { ActiveEffects: null } src)
        {
            src.ActiveEffects = this;
        }
    }

    /// <summary>
    /// CR 800.4a — <paramref name="player"/> has left the game: every effect
    /// that gives them control of an object ends. Each one's teardown restores
    /// the control it replaced (CR 800.4c exiles the object when that
    /// controller has left too).
    /// </summary>
    internal void EndControlGivenTo(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var theirs = _effects.OfType<DefinedEffect>()
            .Where(e => e.Control is not null && ReferenceEquals(e.NamedPlayer, player))
            .ToList();
        EndedSince?.AddRange(theirs);
        using var change = ChangeTogether();
        using var control = TransferTogether(theirs.Count > 1);
        foreach (var effect in theirs) Unregister(effect);
    }

    public void Unregister(ContinuousEffect effect)
    {
        // CR 613 — fire the teardown hook (e.g. restore a temporarily swapped
        // controller) only if the effect was actually registered here.
        if (_startingTogether != null)
        {
            for (var i = 0; i < _startingTogether.Count; i++)
                if (ReferenceEquals(_startingTogether[i].Effect, effect))
                {
                    _startingTogether.RemoveAt(i);
                    return;
                }
        }
        if (_effects.Remove(effect))
        {
            ForgetControl(effect);
            UntrackCopyEffect(effect);
            ForgetOrderedTypes(effect);
            if (StaticCombatPolicy.ReadsDeclaration(effect)) _staticCombatCharacteristics--;
            if (BloodthirstReplacement.Grants(effect)) _bloodthirstGrants--;
            if (UnleashReplacement.Grants(effect)) _unleashGrants--;
            if (RiotReplacement.Grants(effect)) _riotGrants--;
            ForgetStaticGoad(effect);
            ForgetBlockRule(effect);
            ForgetAttackRule(effect);
            ForgetPlainCombatRule(effect);
            ForgetActivationBan(effect);
            _sacrificeRestrictions?.Remove(effect);
            _untapRules?.Remove(effect);
            ForgetTriggerCountRule(effect);
            _abilityTakers.Remove(effect);
            if (effect is DefinedEffect { Condition: { } duration }) CountDuration(duration, -1);
            if (effect is DefinedEffect { EndsOnLossOfControl: true } controlDuration)
                _controlDurations?.Remove(controlDuration);
            _grantEffects.Remove(effect);
            UntrackSelfAbilityGrant(effect);
            effect.OnExpired();
            BumpGeneration();
            // Log-only removal surface — only when an effect was actually
            // dropped (no spurious line for unregistering an unknown effect).
            PublishEffect(effect, added: false);
        }
        if (_eventBus is null) EndFailedPowerDurations();
    }

    /// <summary>
    /// Drop every effect that has ended (<see cref="ContinuousEffect.HasEnded"/>).
    /// An effect that only does not apply right now stays: a static ability
    /// whose condition is false (Dragon's Rage Channeler without delirium,
    /// CR 611.3a) or whose source has not entered yet (Equipment in the
    /// library) must apply again once the condition holds (#3805).
    /// </summary>
    /// <summary>How many times <see cref="Prune"/> has run: a simultaneous move
    /// prunes once, not once per card (#5293).</summary>
    internal long PruneCount { get; private set; }

    public void Prune()
    {
        PruneCount++;
        // CR 613 — an effect that mutated real game state on registration must
        // restore it when it is dropped for going inactive (e.g. a temporary
        // control swap whose target left the battlefield).
        using var change = ChangeTogether();
        Drop(e => e is not DefinedEffect { Condition: not null } && (e.HasEnded() || e.TrackedObjectGone()));
        // Effects may have changed AND permanents may have left play; clear
        // opportunistically to bound cache growth, and bump so any survivor's
        // recompute reflects the dropped effects.
        _cache.Clear();
        _ptCache.Clear();
        _typesCache.Clear();
        _lostCache?.Clear();
        BumpGeneration();
    }

    /// <summary>
    /// Compute the current characteristics of a creature by applying all
    /// matching effects in layer order. Starts from printed values, runs
    /// effects, returns the final working set.
    /// </summary>
    public CreatureCharacteristics Compute(Creature creature)
    {
        return (CreatureCharacteristics)Compute((Permanent)creature);
    }

    /// <summary>
    /// CR 613 — compute the current characteristics of any permanent by
    /// applying all matching effects in layer order. For creatures this
    /// returns a <see cref="CreatureCharacteristics"/> (so existing
    /// creature-side mutators keep working via the
    /// <see cref="ContinuousEffect.Apply(PermanentCharacteristics)"/>
    /// default dispatch); for non-creature permanents it returns a plain
    /// <see cref="PermanentCharacteristics"/>.
    /// </summary>
    public PermanentCharacteristics Compute(Permanent permanent)
    {
        if (permanent == null) throw new ArgumentNullException(nameof(permanent));
        // A fresh cached result needs no pass, so a nested read served from
        // the cache is not a re-entry.
        if (_cache.TryGetValue(permanent, out var cached) && cached.gen == _generation)
        {
            var clone = CloneLayered(cached.chars, permanent);
            ApplyCounterPostlude(clone, permanent);
            return clone;
        }
        if (!EnterPass(permanent, PassKind.Full))
        {
            // Re-entered for the same permanent: an effect's applicability
            // depends on the pass it is part of. Answer with the printed
            // characteristics rather than recurse until the stack overflows.
            var printed = SeedPrintedCharacteristics(permanent);
            ApplyCounterPostlude(printed, permanent);
            return printed;
        }
        try { return ComputeCore(permanent); }
        finally { ExitPass(permanent, PassKind.Full); }
    }

    // The cached layer result has the current keywords. Only P/T counters are
    // added by Compute's postlude, so keyword queries do not need its defensive clone.
    internal bool ContainsKeyword(Permanent permanent, string keyword, string? alternate)
    {
        var keywords = KeywordsForRead(permanent);
        return keywords.Contains(keyword) || alternate is not null && keywords.Contains(alternate);
    }

    internal int CountKeywordInstances(Permanent permanent, string keyword) =>
        KeywordsForRead(permanent).InstancesOf(keyword);

    internal int PrintedAttackRequirements(Permanent permanent)
    {
        var keywords = KeywordsForRead(permanent);
        return keywords.InstancesOf(CombatAbilities.AttacksEachCombat) + keywords.InstancesOf(CombatAbilities.AttacksThisCombat);
    }

    // Like the keyword names, their numbers are final before the P/T counter postlude.
    internal IEnumerable<int> KeywordValuesOf(Permanent permanent, string keyword) =>
        LayeredForRead(permanent).ValuesOf(keyword);

    internal bool ContainsSupertype(Permanent permanent, CardSupertype supertype) =>
        SupertypesForRead(permanent).Contains(supertype);

    // CR 613.1d, 613.6 — supertypes are settled by layer 4, and counters add none. A read made inside a pass
    // (a selector of a later layer, ability grants being reconciled) stops at the type layers, so it cannot
    // re-enter the full pass it is part of. Outside a pass the full result is computed and kept, as a state
    // check or a declaration reads many characteristics of the same permanent.
    private IReadOnlySet<CardSupertype> SupertypesForRead(Permanent permanent) =>
        IndependentTokenSnapshot(permanent, Layer.Type)?.Values.Supertypes
        ?? (t_passes is { Count: > 0 } || _syncingAbilityGrants
            ? TypeLine(permanent).supertypes
            : LayeredForRead(permanent).Supertypes);

    // CR 613.1e: as SupertypesForRead. A selector of a later layer stops at layer 5; any other read uses the kept result.
    internal IReadOnlySet<Majik.Core.ValueObjects.ManaColor> ColorsForRead(Permanent permanent) =>
        t_passes is { Count: > 0 } || _syncingAbilityGrants ? EffectiveColors(permanent) : LayeredForRead(permanent).Colors;

    private KeywordSet KeywordsForRead(Permanent permanent) => LayeredForRead(permanent).Keywords;

    // Read only: a fresh result is the cached one itself, not a copy.
    private PermanentCharacteristics LayeredForRead(Permanent permanent) =>
        _cache.TryGetValue(permanent, out var cached) && cached.gen == _generation
            ? cached.chars : Compute(permanent);

    /// <summary>CR 608.2h, 702.16e. Keep the effective qualities a departing damage source may need.
    /// The copiable values already hold the unchanged characteristics.</summary>
    internal DamageSourceCharacteristics DamageCharacteristicsOf(Permanent permanent, ObjectCharacteristics copiable, int manaValue)
    {
        var current = LayeredForRead(permanent);
        var types = Save(current.Types, copiable.Types);
        var subtypes = Save(current.Subtypes, copiable.Subtypes);
        var supertypes = Save(current.Supertypes, copiable.Supertypes);
        var colors = Save(current.Colors, copiable.Colors);
        var facts = DamageSourceFacts.None;
        if (current.Keywords.Contains("Flying")) facts |= DamageSourceFacts.Flying;
        if (current.Keywords.Contains("Trample")) facts |= DamageSourceFacts.Trample;
        if (current.Keywords.Contains("First strike")) facts |= DamageSourceFacts.FirstStrike;
        if (!permanent.IsPhasedOut && permanent.LiveState.AttachmentList.Exists(static link =>
                link.Current is Permanent { IsPresentOnBattlefield: true } attachment
                && CurrentCharacteristics.HasSubtype(attachment, CardSubtype.Aura))) facts |= DamageSourceFacts.Enchanted;
        var combat = CombatStatus.Of(permanent);
        if (combat?.AttackOf(permanent) is { } attack)
        {
            facts |= DamageSourceFacts.Attacking;
            if (combat.WasBlocked(attack.Attacker)) facts |= DamageSourceFacts.Blocked;
            else if (combat.BlockersDeclared) facts |= DamageSourceFacts.Unblocked;
        }
        return new(types, subtypes, supertypes, colors, manaValue, facts);

        static ImmutableHashSet<T> Save<T>(HashSet<T> effective, ImmutableHashSet<T> copiable)
        {
            if (effective.Count != copiable.Count) return effective.ToImmutableHashSet();
            // Enumerate the concrete set so comparing unchanged characteristics allocates nothing.
            foreach (var value in effective)
                if (!copiable.Contains(value)) return effective.ToImmutableHashSet();
            return copiable;
        }
    }

    // CR 509.1b, 613.4 — what a declaration reads of an object is its layer result as it is now, the one the cache holds for
    // this generation (every change to the layers advances it), not a pass worked out again for each pair of an offer. A read
    // with no fresh result computes and keeps one.
    private PermanentCharacteristics Settled(Permanent permanent) =>
        _cache.TryGetValue(permanent, out var cached) && cached.gen == _generation ? cached.chars : Compute(permanent);

    internal uint LandwalkKeywordsOf(Permanent permanent)
    {
        uint walks = 0;
        foreach (var keyword in KeywordsForRead(permanent))
            walks |= Landwalk.Find(keyword)?.Bit ?? 0;
        return walks;
    }

    internal uint MatchingLandwalksOf(Permanent permanent, uint alreadyMatched)
    {
        var current = Settled(permanent);
        return Landwalk.Matching(current.Types, current.Subtypes, current.Supertypes, alreadyMatched);
    }

    internal bool HasSettledType(Permanent permanent, CardType type) =>
        Settled(permanent).Types.Contains(type);

    internal bool HasSettledColor(Permanent permanent, Majik.Core.ValueObjects.ManaColor color) =>
        Settled(permanent).Colors.Contains(color);

    internal bool HasSettledSupertype(Permanent permanent, Majik.Core.Cards.Types.CardSupertype supertype) =>
        SupertypesForRead(permanent).Contains(supertype);

    private enum PassKind { Full, Keywords, Colors, Types, Names }

    /// <summary>The layer passes running on this thread, by service and
    /// permanent. A pass is synchronous, so a thread-local set sees exactly
    /// the nesting of the current computation.</summary>
    [ThreadStatic] private static HashSet<(ContinuousEffectsService, Permanent, PassKind)>? t_passes;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Permanent, object> ReportedReentry = new();

    /// <summary>CR 613 — an effect whose applicability reads the very pass it
    /// is part of would recurse without end (a stack overflow cannot be
    /// caught and would end the process). Detect the re-entry, report it once
    /// per permanent as a contained fault, and let the caller fall back.</summary>
    private bool EnterPass(Permanent permanent, PassKind kind)
    {
        t_passes ??= new HashSet<(ContinuousEffectsService, Permanent, PassKind)>();
        if (kind == PassKind.Full && t_passes.Count > 0) CountNestedFullPass();
        if (t_passes.Add((this, permanent, kind)))
        {
            if (kind == PassKind.Types) TypesPasses++;
            return true;
        }
        if (!_observing && ReportedReentry.TryAdd(permanent, new object()))
        {
            // Nothing is thrown: the report carries where it was raised
            // (new StackTrace()), so a fault signature names the re-entry
            // (#3890), not "no engine frame".
            var reentry = Majik.Core.Game.EngineDiagnostics.WithOrigin(
                new InvalidOperationException($"Layer pass re-entered for {permanent.Name} ({kind})."),
                new System.Diagnostics.StackTrace());
            Majik.Core.Game.EngineDiagnostics.Report(reentry,
                $"{permanent.Name}: a continuous effect's applicability depends on the layer pass it is part of (CR 613); its printed characteristics were used for the inner read");
        }
        return false;
    }

    private void ExitPass(Permanent permanent, PassKind kind) => t_passes?.Remove((this, permanent, kind));

    /// <summary>How many times a full layer pass was asked for while a pass of this service was running,
    /// for any permanent. NoFullPassInsideAPassGuardTests holds it at zero.</summary>
    internal int NestedFullPasses { get; private set; }

    /// <summary>How many type-line passes (layers 1-4) have run: at most one for each permanent and generation.</summary>
    internal int TypesPasses { get; private set; }

    private void CountNestedFullPass()
    {
        foreach (var (service, _, _) in t_passes!)
        {
            if (!ReferenceEquals(service, this)) continue;
            NestedFullPasses++;
            return;
        }
    }

    // The first base-size read extends the layer cache for this game or projection.
    // ReadCaches swaps the whole cache, including these rows, even at the same generation.
    private sealed class BaseSizeCache(Dictionary<Permanent, (long gen, PermanentCharacteristics chars)> layered)
        : Dictionary<Permanent, (long gen, PermanentCharacteristics chars)>(layered, ReferenceEqualityComparer.Instance)
    {
        internal long Generation;
        internal readonly Dictionary<Permanent, (int Power, int Toughness)?> Sizes = new(ReferenceEqualityComparer.Instance);

        internal void Keep(Permanent permanent, PermanentCharacteristics chars) =>
            Sizes[permanent] = chars is CreatureCharacteristics body && body.Types.Contains(CardType.Creature)
                ? (body.Power, body.Toughness) : null;
    }

    internal (int Power, int Toughness)? BaseSizeOf(Permanent permanent)
    {
        if (t_passes is { Count: > 0 }) return null; // no base-size selector runs inside a layer pass
        if (_cache is not BaseSizeCache cache)
        {
            cache = new BaseSizeCache(_cache);
            _cache = cache;
        }
        if (cache.Generation != _generation)
        {
            cache.Sizes.Clear();
            cache.Generation = _generation;
        }
        if (cache.Sizes.TryGetValue(permanent, out var size)) return size;
        if (!EnterPass(permanent, PassKind.Full)) return null;
        try { ComputeCore(permanent, cache); }
        finally { ExitPass(permanent, PassKind.Full); }
        cache.Sizes.TryAdd(permanent, null);
        return cache.Sizes[permanent];
    }

    private PermanentCharacteristics ComputeCore(Permanent permanent, BaseSizeCache? baseSize = null)
    {
        var genAtEntry = _generation;

        // ----- (b) generation-counter cache -----------------------------
        // Serve a fresh-generation cached LAYERED result if present. The
        // returned value is a defensive clone (some callers read-mutate the
        // working set), with the cheap Layer-7c counter delta re-applied on
        // top per-call (counters are excluded from the cache — see the field
        // INVARIANT note).
        if (baseSize is null && _cache.TryGetValue(permanent, out var entry) && entry.gen == genAtEntry)
        {
            var clone = CloneLayered(entry.chars, permanent);
            ApplyCounterPostlude(clone, permanent);
            return clone;
        }

        // ----- (a) zero-effect fast path --------------------------------
        // With no continuous effects registered, the entire CR-613 layer
        // pipeline (SyncAbilityGrants / the LINQ filter /
        // GroupBy / per-layer TopoSort) collapses to "printed values + the
        // Layer-7c counter delta". This is a strict simplification under the
        // _effects.Count == 0 precondition — behaviourally identical to the
        // full path, just allocation-free. Cache the printed (layered) result
        // and re-apply the counter delta on the returned clone.
        if (_effects.Count == 0)
        {
            return KeepWithoutEffects(permanent, SeedPrintedCharacteristics(permanent), genAtEntry, baseSize);
        }

        var chars = SeedPrintedCharacteristics(permanent, SelfGrantedKeywords(permanent));
        var typeLayer = TypeLayerAt(permanent);
        var applicable = CharacteristicEffectsOn(permanent, typeLayer, Layer.Rules);

        // CR 613.1c / 613.7b — creature-row upgrade for animated NON-creature
        // permanents (manlands: Creeping Tar Pit, Mutavault, Blinkmoth Nexus;
        // Earthbend on a Land; Karn-animated artifacts). A Land/Artifact built
        // as a non-Creature C# instance seeds a plain
        // PermanentCharacteristics with no P/T slot, so a Layer-7b "becomes a
        // 0/0" set-base and the Layer-7c counter postlude have nowhere to
        // land. When a Layer-4 effect in this Compute pass grants
        // CardType.Creature to the permanent, re-seed the working set as a
        // CreatureCharacteristics with base P/T 0/0 BEFORE the pipeline runs,
        // so the animated form's P/T surfaces through Compute (and therefore
        // combat math, which reads it). Printed Creature instances already
        // seed a creature row above, so this only fires for the animate case.
        if (chars is not CreatureCharacteristics && (typeLayer is null
            ? GrantsCreatureType(permanent, applicable)
            : typeLayer.View[permanent.Ref].Is(CardType.Creature)))
        {
            chars = ReseedAsCreatureRow(chars, permanent);
        }

        // CR 613.1, 613.6. Every step below comes from this list, also the color and the base power that an effect
        // of an earlier layer settles later. With nothing in it there is nothing to group or sort.
        if (applicable.Count == 0) return KeepWithoutEffects(permanent, chars, genAtEntry, baseSize);

        // CR 613.4a — the object's own characteristic-defining P/T applies in
        // layer 7a: after layers 1-6, before every other layer-7 effect. Its own
        // "gets +N/+N" ability applies in 7c (613.4c), after every 7b set and
        // before a 7d switch; modifications commute, so first in 7c will do.
        var typed = false;
        var defined = false;
        var modified = false;
        var counters = KeywordCounters.On(permanent);
        if (applicable is [var only])
        {
            // CR 613.6, 613.8. Its selected object carries through to later
            // layers. A lone effect needs no dependency graph or group lists.
            Span<Layer> layers = stackalloc Layer[StepsOfAnEffect];
            var count = 0;
            for (var step = 0; step < StepsOfAnEffect; step++)
                if (LayerOfStep(only, step) is { } at) layers[count++] = at;
            var orderedLayers = layers[..count];
            orderedLayers.Sort();
            foreach (var layer in orderedLayers)
                if (PrepareLayer(layer)) ApplyEffect(layer, only);
        }
        else
        {
            // CR 613.8 — group by layer, then dependency-sort within each group.
            var steps = new List<(int Layer, ContinuousEffect Effect)>(applicable.Count);
            for (var step = 0; step < StepsOfAnEffect; step++)
                foreach (var effect in applicable)
                    if (LayerOfStep(effect, step) is { } at) steps.Add(((int)at, effect));
            foreach (var group in steps.GroupBy(step => step.Layer, step => step.Effect).OrderBy(g => g.Key))
            {
                var layer = (Layer)group.Key;
                if (!PrepareLayer(layer)) continue;
                foreach (var effect in TopoSortByDependencies(group.ToList())) ApplyEffect(layer, effect);
            }
        }
        if (!typed) SettleCreatureTypes(chars);
        counters.ApplyRest(chars);
        if (!defined) ApplyCharacteristicDefiningPowerToughness(chars, permanent);
        if (!modified) StartModifiers();

        // Cache the LAYERED result against the generation we SEEDED from
        // (genAtEntry). The counter delta is applied only to the returned value.
        _cache[permanent] = (genAtEntry, chars);
        var computed = CloneLayered(chars, permanent);
        ApplyCounterPostlude(computed, permanent);
        return computed;

        bool PrepareLayer(Layer layer)
        {
            if (layer == Layer.Type && typeLayer is not null)
            {
                typeLayer.Apply(permanent, chars);
                return false;
            }
            if (!typed && layer > Layer.Type)
            {
                SettleCreatureTypes(chars);
                typed = true;
            }
            if (layer > Layer.Abilities) counters.ApplyRest(chars);
            if (!defined && layer >= Layer.PT_Cda)
            {
                ApplyCharacteristicDefiningPowerToughness(chars, permanent);
                defined = true;
            }
            if (!modified && layer >= Layer.PT_Modify)
            {
                StartModifiers();
                modified = true;
            }
            return true;
        }

        void ApplyEffect(Layer layer, ContinuousEffect effect)
        {
            if (layer == Layer.Abilities) counters.ApplyBefore(chars, effect.Timestamp);
            // CR 707.2 — only the copy and own-symbol effects supply the object's own abilities.
            var own = effect is DefinedStaticEffect { IsOwnSymbolEffect: true }
                || DefinedEffects.GrantOf(effect) is { IsUnderOwnSymbol: true };
            chars.Keywords.Applying = own || effect.Layer == Layer.Copy ? null : effect.Origin;
            chars.Keywords.ApplyingPrinted = own;
            effect.ApplyIn(layer, chars);
            chars.Keywords.Applying = null;
            chars.Keywords.ApplyingPrinted = false;
            if (layer == Layer.PT_Switch && chars is CreatureCharacteristics creatureRow)
                creatureRow.Switched = !creatureRow.Switched;
        }

        void StartModifiers()
        {
            // CR 208.4b, 613.4: the pair after 7a and 7b, before modifications, counters or a switch.
            baseSize?.Keep(permanent, chars);
            ApplyOwnPowerToughnessModifier(chars, permanent);
        }
    }

    private const int StepsOfAnEffect = 5;

    // CR 613.6. Every layer an effect acts in: its own, and the ones it goes on in. One effect alone and a group
    // both read this list. A group keeps its order inside a layer: abilities given early come first.
    private static Layer? LayerOfStep(ContinuousEffect effect, int step) => step switch
    {
        0 => effect.GrantsAbilitiesBeforeItsLayer ? Layer.Abilities : null,
        1 => effect.Layer,
        2 => ContinuesInColor(effect) ? Layer.Color : null,
        3 => effect is DefinedStaticEffect { HasLaterBasePowerAndToughness: true } ? Layer.PT_SetBase : null,
        _ => effect is DefinedStaticEffect { HasLaterPowerAndToughnessBonus: true } ? Layer.PT_Modify : null,
    };

    // The layered result of a permanent no continuous effect applies to: its own abilities and counters only.
    private PermanentCharacteristics KeepWithoutEffects(Permanent permanent, PermanentCharacteristics chars, long generation,
        BaseSizeCache? baseSize)
    {
        var own = SettleCreatureTypes(chars);
        KeywordCounters.On(permanent).ApplyRest(own);
        ApplyCharacteristicDefiningPowerToughness(own, permanent);
        baseSize?.Keep(permanent, own);
        ApplyOwnPowerToughnessModifier(own, permanent);
        _cache[permanent] = (generation, own);
        var result = CloneLayered(own, permanent);
        ApplyCounterPostlude(result, permanent);
        return result;
    }

    /// <summary>
    /// CR 613 / 708.2 — current (power, toughness) of a creature after the full
    /// layer pipeline + Layer-7c counter postlude, served from a dedicated
    /// SCALAR cache so the hot P/T read path allocates nothing on a cache hit.
    ///
    /// <para>This is the zero-allocation fast lane behind
    /// <see cref="Creature.GetPower"/> / <see cref="Creature.GetToughness"/>.
    /// On a hit it returns two ints without cloning the layered working set or
    /// touching any HashSet; on a miss it falls back to the full
    /// <see cref="Compute(Permanent)"/> (populating BOTH the layered and the
    /// scalar caches) and returns the freshly-computed P/T. The value is
    /// identical to reading <c>Compute(creature).Power/.Toughness</c> — the
    /// scalar cache is keyed by the same generation, so any P/T-affecting
    /// mutation (anthem register/unregister, base-P/T setter, counter add/
    /// remove, strip, EOT expiry, CDA input via the event bus) invalidates it
    /// in lock-step with the layered cache.</para>
    /// </summary>
    public (int Power, int Toughness) ComputePowerToughness(Creature creature)
    {
        if (creature == null) throw new ArgumentNullException(nameof(creature));

        var genAtEntry = _generation;

        // Zero-allocation hit: fresh-generation scalar entry → return the two
        // ints directly. No CloneLayered, no HashSet allocations.
        if (_ptCache.TryGetValue(creature, out var pt) && pt.gen == genAtEntry)
        {
            return (pt.power, pt.toughness);
        }

        if (IndependentTokenSnapshot(creature, Layer.PT_Switch) is { DefinedPowerToughness: null, PowerToughnessModifier: null,
            Values: { Power: { } basePower, Toughness: { } baseToughness } values } && values.Is(CardType.Creature))
        {
            var (counterPower, counterToughness) = creature.Counters.PowerToughnessShift();
            _ptCache[creature] = (genAtEntry, basePower + counterPower, baseToughness + counterToughness);
            return (basePower + counterPower, baseToughness + counterToughness);
        }

        // Miss → run the full pipeline once (this also (re)populates the layered
        // _cache). Compute folds in the Layer-7c counter postlude, so the P/T it
        // returns is final. Store the scalars against the generation we SEEDED
        // from — matching Compute's own cache-store discipline (mid-pass grant
        // side-effects may have bumped _generation; keying on genAtEntry keeps
        // this entry invalidated exactly when the layered entry is).
        // CR 711 — a Creature C# instance can compute as a NON-creature when
        // flipped to a non-creature DFC back (a planeswalker back), in which
        // case the result is a plain PermanentCharacteristics carrying no P/T.
        // Treat that as 0/0 (it is not currently a creature; the
        // creature-death SBA gates on effective creature-ness, so the 0
        // toughness never wrongly kills it).
        var computed = Compute((Permanent)creature);
        var (power, toughness) = computed is CreatureCharacteristics cc
            ? (cc.Power, cc.Toughness)
            : (0, 0);
        _ptCache[creature] = (genAtEntry, power, toughness);
        return (power, toughness);
    }

    /// <summary>
    /// CR 613.1 — seed a permanent's printed/static working set: printed P/T
    /// (creatures), printed card types + subtypes, printed keyword markers,
    /// and the printed/static colour set. SHARED by both the zero-effect fast
    /// path and the full layer pipeline so the two can never diverge.
    /// </summary>
    /// <param name="granted">Ability objects to leave out: the ones grants put on the
    /// permanent, for a reader that applies the grants itself (the layer engine's capture).</param>
    internal static PermanentCharacteristics SeedPrintedCharacteristics(
        Permanent permanent, HashSet<IAbility>? granted = null)
    {
        if (permanent.IsFaceDown) return SeedFaceDown(permanent, granted);

        // CR 712.6d — a transforming permanent with its back face up has the
        // back face's characteristics: every read below goes through
        // Card.UpBackFace. A back face that is not a creature (a planeswalker)
        // has no power or toughness.
        PermanentCharacteristics chars;
        var selection = Definitions.SelectedFaces.Multi(permanent);
        if (selection is { } selected && selected.TypeLine.Any(p => p.Types.Contains(CardType.Creature)))
        {
            chars = new CreatureCharacteristics
            {
                Power = selected.Power ?? permanent.PrintedPowerToughness?.Power ?? 0,
                Toughness = selected.Toughness ?? permanent.PrintedPowerToughness?.Toughness ?? 0,
                CharacteristicPowerToughness = permanent.CharacteristicPowerToughness,
                PowerToughnessModifier = permanent.PowerToughnessModifier,
            };
        }
        else if (selection is not null) chars = new PermanentCharacteristics();
        else if (permanent is Creature creature && creature.UpBackFace is not { IsCreature: false })
        {
            chars = new CreatureCharacteristics
            {
                Power = creature.BasePower,
                Toughness = creature.BaseToughness,
                CharacteristicPowerToughness = creature.CharacteristicPowerToughness,
                PowerToughnessModifier = creature.PowerToughnessModifier,
            };
        }
        else if (permanent.UpBackFace is { IsCreature: true } back)
        {
            // CR 712.6d, 111.10i — a front face that is no creature with a
            // creature back face up (an Incubator token as a Phyrexian).
            chars = new CreatureCharacteristics { Power = back.Power, Toughness = back.Toughness };
        }
        else
        {
            chars = new PermanentCharacteristics();
        }

        // CR 707.2 / 613.2 (Layer 1) — seed the printed name + mana cost;
        // CopyEffects (Layer 1) overwrites them when this
        // permanent is a copy. Read back via GetEffectiveName / GetEffectiveManaCost.
        chars.Names = CardNames.Printed(permanent, selection);
        chars.ManaCost = selection?.Cost ?? permanent.ManaCost;
        // Seed printed types; Layer 4 effects add/remove on top.
        foreach (var t in permanent.CardTypes) chars.Types.Add(t);
        // Seed printed subtypes; Layer 4 effects add/remove on top.
        foreach (var st in permanent.Subtypes) chars.Subtypes.Add(st);
        // CR 205.4 / 613.1d — seed printed supertypes; layer 4 effects
        // add and remove on top. Mirrors the colour-set seed below.
        foreach (var sup in permanent.Supertypes) chars.Supertypes.Add(sup);
        // Every keyword of the face that is up, lost or not: layer 6 takes them in its turn.
        foreach (var ability in permanent.AbilitiesOnUpFace)
        {
            if (ability is KeywordAbility { FromCountedGrant: true }) continue;
            if (KeywordAbility.NameOf(ability) is not { } keyword || granted?.Contains(ability) == true) continue;
            if (BloodthirstReplacement.IsKeyword(keyword))
            {
                if (ability is not KeywordAbility marker || !BloodthirstReplacement.IsMarker(marker)) continue;
                (chars.PrintedBloodthirst ??= []).Add(marker.Arg);
            }
            chars.Keywords.AddInstance(keyword);
            if (ability is KeywordAbility { Arg: { } value }) chars.KeywordValues.Add((keyword, value));
        }
        // A back face's keywords, also when its card has no controller yet to
        // attach their markers to.
        foreach (var kw in permanent.UpBackFace?.Keywords ?? Array.Empty<string>())
        {
            chars.Keywords.Add(kw);
        }
        // CR 105 / 613.1e — seed the printed/static colour set (mana-cost
        // pips + colour indicator + token override + Devoid). Layer 5
        // SET / ADD colour effects mutate this on top.
        foreach (var c in Majik.Core.Cards.CardColors.GetColors(permanent))
        {
            chars.Colors.Add(c);
        }

        return chars;
    }

    /// <summary>
    /// CR 708.2a, 613.2b — what the layers start from for a face-down
    /// permanent, whatever card is under it: a 2/2 creature with no name, mana
    /// cost, colour, subtype or supertype, and only the abilities face-down
    /// status gives it (cloak's ward). Layer 1b comes after the copy effects of
    /// 1a, so a copy effect on a face-down permanent changes nothing
    /// (<see cref="DefinedEffects.Apply"/>); layers 2-7 apply on top.
    /// </summary>
    private static CreatureCharacteristics SeedFaceDown(Permanent permanent, HashSet<IAbility>? granted)
    {
        var chars = new CreatureCharacteristics { Power = FaceDownSize, Toughness = FaceDownSize, Name = "", ManaCost = "" };
        chars.Types.Add(Majik.Core.Cards.Types.CardType.Creature);
        var own = permanent.FaceDownAbilitiesKept(removed: false);
        foreach (var kw in permanent.AbilitiesOnUpFace.OfType<KeywordAbility>())
        {
            if (own?.Contains(kw) != true || granted?.Contains(kw) == true) continue;
            chars.Keywords.AddInstance(kw.Keyword);
            if (kw.Arg is { } value) chars.KeywordValues.Add((kw.Keyword, value));
        }
        return chars;
    }

    internal const int FaceDownSize = 2;

    /// <summary>CR 205.3d — layer 4 has applied, so the card types are final: an
    /// object that is no creature and not kindred has no creature types.</summary>
    private static PermanentCharacteristics SettleCreatureTypes(PermanentCharacteristics chars)
    {
        if (!chars.Types.CanHaveCreatureTypes()) chars.Subtypes.RemoveWhere(CreatureTypes.IsCreatureType);
        return chars;
    }

    /// <summary>
    /// CR 613.1c — does the Layer-4 (type-changing) pass grant
    /// <see cref="CardType.Creature"/> to a NON-creature
    /// <paramref name="permanent"/>? Drives the creature-row upgrade in
    /// <see cref="Compute(Permanent)"/> so an animated Land/Artifact gets a
    /// P/T row (manlands + Earthbend). Applies ONLY the Type-layer effects
    /// from <paramref name="applicable"/> — in the same dependency order the
    /// full pass uses — to a throwaway type set seeded from the printed
    /// types, then checks for Creature.
    /// </summary>
    private bool GrantsCreatureType(Permanent permanent, List<ContinuousEffect> applicable)
    {
        // Fast exit: no Layer-1 or Layer-4 effect at all → printed types decide, and a
        // non-Creature instance is never printed as a creature here.
        // #3981 — Layer 1 too: a non-creature permanent that becomes a copy of
        // a creature (Shifting Woodland, CR 707.2) is a creature from the copy
        // layer, and needs the creature row for the copied P/T; without it its
        // toughness read 0 and it died to CR 704.5f.
        var typeLayers = applicable
            .Where(e => e.Layer == Layer.Copy || e.Layer == Layer.Type)
            .ToList();
        if (typeLayers.Count == 0) return false;

        // Apply just the copy and Type layers (CR 613.1a, 613.1c), in order, to
        // a probe row seeded from the printed types, honouring the same
        // intra-layer dependency order.
        var probe = new PermanentCharacteristics();
        foreach (var t in SeedPrintedCharacteristics(permanent).Types) probe.Types.Add(t);
        foreach (var layer in typeLayers.GroupBy(e => (int)e.Layer).OrderBy(g => g.Key))
        {
            foreach (var effect in TopoSortByDependencies(layer.ToList()))
            {
                effect.Apply(probe);
            }
        }
        return probe.Types.Contains(Majik.Core.Cards.Types.CardType.Creature);
    }

    /// <summary>
    /// Promote a plain <see cref="PermanentCharacteristics"/> working set to a
    /// <see cref="CreatureCharacteristics"/>, preserving every characteristic
    /// already seeded (types, subtypes, supertypes, keywords, colours). Used
    /// by the creature-row upgrade once a Layer-4 Creature grant is detected.
    /// Its base power and toughness are the card's printed ones (CR 301.7a, a
    /// Vehicle), else 0/0 until a layer-7 effect sets them.
    /// </summary>
    private static CreatureCharacteristics ReseedAsCreatureRow(PermanentCharacteristics src, Permanent permanent)
    {
        var printed = permanent.PrintedPowerToughness;
        var dst = new CreatureCharacteristics
        {
            Power = printed?.Power ?? 0,
            Toughness = printed?.Toughness ?? 0,
            CharacteristicPowerToughness = permanent.CharacteristicPowerToughness,
            PowerToughnessModifier = permanent.PowerToughnessModifier,
        };
        dst.Names = src.Names;
        dst.ManaCost = src.ManaCost;
        foreach (var t in src.Types) dst.Types.Add(t);
        dst.Subtypes.EnsureCapacity(src.Subtypes.Count);
        foreach (var st in src.Subtypes) dst.Subtypes.Add(st);
        foreach (var sup in src.Supertypes) dst.Supertypes.Add(sup);
        dst.Keywords.CopyFrom(src.Keywords);
        dst.KeywordValues.AddRange(src.KeywordValues);
        foreach (var c in src.Colors) dst.Colors.Add(c);
        return dst;
    }

    /// <summary>
    /// Deep-copy the layered working set (everything EXCEPT the Layer-7c
    /// counter delta, which is re-applied per-call). Callers may read-mutate
    /// the returned set, so cache hits must never hand back the stored
    /// instance.
    /// </summary>
    private static PermanentCharacteristics CloneLayered(PermanentCharacteristics src, Permanent permanent)
    {
        PermanentCharacteristics dst;
        if (src is CreatureCharacteristics scc)
        {
            dst = new CreatureCharacteristics { Power = scc.Power, Toughness = scc.Toughness, Switched = scc.Switched };
        }
        else
        {
            dst = new PermanentCharacteristics();
        }
        dst.Names = src.Names;
        dst.ManaCost = src.ManaCost;
        foreach (var t in src.Types) dst.Types.Add(t);
        dst.Subtypes.EnsureCapacity(src.Subtypes.Count);
        foreach (var st in src.Subtypes) dst.Subtypes.Add(st);
        foreach (var sup in src.Supertypes) dst.Supertypes.Add(sup);
        dst.Keywords.CopyFrom(src.Keywords);
        dst.KeywordValues.AddRange(src.KeywordValues);
        foreach (var c in src.Colors) dst.Colors.Add(c);
        return dst;
    }

    /// <summary>
    /// CR 122.1b — the keywords a permanent's keyword counters give it, applied
    /// in layer 6 in timestamp order with the effects there (CR 613.1f,
    /// 613.7c): "loses all abilities" takes away the counters' keywords put on
    /// before it, not later ones. The layered cache holds them, and a change of
    /// counters ends it (<see cref="Majik.Core.Counters.CounterCollection.InvalidateCharacteristics"/>).
    /// </summary>
    private sealed class KeywordCounters(
        Permanent? holder, List<(Majik.Core.Layers.Timestamp Since, string Keyword)> pending)
    {
        private static readonly KeywordCounters None = new(null, []);
        private int _next;

        public static KeywordCounters On(Permanent permanent)
        {
            if (!permanent.IsPresentOnBattlefield) return None;
            List<(Majik.Core.Layers.Timestamp Since, string Keyword)>? found = null;
            foreach (var (type, count) in permanent.Counters.All)
            {
                if (count > 0 && Majik.Core.Layers.CounterRules.Keyword(type) is { } keyword)
                    (found ??= []).Add((permanent.Counters.Since(type), keyword));
            }
            if (found is null) return None;
            found.Sort(static (a, b) => a.Since.CompareTo(b.Since));
            return new KeywordCounters(permanent, found);
        }

        public void ApplyBefore(PermanentCharacteristics chars, Majik.Core.Layers.Timestamp stamp)
        {
            while (_next < pending.Count && pending[_next].Since.CompareTo(stamp) < 0)
                Give(chars, pending[_next++].Keyword);
        }

        public void ApplyRest(PermanentCharacteristics chars)
        {
            while (_next < pending.Count) Give(chars, pending[_next++].Keyword);
        }

        // CR 122.1b — a keyword counter gives the permanent the keyword: added, by the
        // permanent that has the counter (nothing records who put it there).
        private void Give(PermanentCharacteristics chars, string keyword)
        {
            chars.Keywords.Applying = new AbilityOrigin(holder);
            chars.Keywords.Add(keyword);
            chars.Keywords.Applying = null;
        }
    }

    /// <summary>The counts worked out in the current generation, by what is counted and for whom. A value is only ever
    /// put into a layer result of the same generation, so it is never older than the power it is part of.</summary>
    private (long Generation, Dictionary<(Layers.Quantity Quantity, Player? You), int>? Values) _sharedCounts;

    /// <summary>How many counts were worked out for sharing: one for each count, "you" and generation.</summary>
    internal int SharedCountsTaken { get; private set; }

    /// <summary>CR 613.4. The number of <paramref name="quantity"/>, a count of <paramref name="group"/>, inside a layer
    /// pass: worked out once for every object that counts the same for the same player.</summary>
    internal int SharedCount(Layers.Quantity quantity, Targeting.ZoneSelector group, in LiveScope scope)
    {
        var sharing = LiveDefinition.SharingOf(group.Filter);
        // "Other" takes one from a number, not from a set of types.
        if (sharing == LiveDefinition.Sharing.No
            || (group.Zone == ZoneType.Graveyard ? scope.ProposedSpell is not null || scope.Entering is not null : PassBelowTheResultIsRunning())
            || sharing == LiveDefinition.Sharing.LessTheSource && quantity is not Layers.Quantity.CountOf)
            return LiveDefinition.Evaluate(quantity, scope);

        // With no source, nothing is "the source": "other" then leaves nobody out.
        var everyone = scope with { Source = null };
        var generation = _generation;
        if (_sharedCounts.Values is not { } values) _sharedCounts = (generation, values = []);
        else if (_sharedCounts.Generation != generation)
        {
            values.Clear();
            _sharedCounts.Generation = generation;
        }
        if (!values.TryGetValue((quantity, scope.You), out var count))
        {
            count = LiveDefinition.Evaluate(quantity, everyone);
            SharedCountsTaken++;
            if (_generation == generation && ReferenceEquals(_sharedCounts.Values, values)) values[(quantity, scope.You)] = count;
        }
        return sharing == LiveDefinition.Sharing.LessTheSource && scope.Source is { } source && source.Zone == group.Zone
            && LiveDefinition.Matches(group.Filter, everyone, source) ? count - 1 : count;
    }

    // A pass for a type line or another early layer answers a read of its own object with the printed one, which is no
    // number to share.
    private static bool PassBelowTheResultIsRunning()
    {
        if (t_passes is null) return false;
        foreach (var (_, _, kind) in t_passes)
            if (kind != PassKind.Full) return true;
        return false;
    }

    private void ApplyCharacteristicDefiningPowerToughness(PermanentCharacteristics chars, Permanent permanent)
    {
        if (chars is not CreatureCharacteristics { CharacteristicPowerToughness: { } ability } cc) return;
        if (Majik.Core.Cards.CharacteristicContext.For(permanent, this, inLayerPass: true) is not { } ctx) return;
        if (ability.Power is { } power) cc.Power = power(ctx);
        if (ability.Toughness is { } toughness)
            cc.Toughness = ability.Formula is { Power: not null } formula && formula.Power == formula.Toughness
                ? cc.Power : toughness(ctx);
    }

    private void ApplyOwnPowerToughnessModifier(PermanentCharacteristics chars, Permanent permanent)
    {
        // CR 113.6 — a static ability that is not characteristic-defining
        // functions only on the battlefield.
        if (chars is not CreatureCharacteristics { PowerToughnessModifier: { } ability } cc) return;
        if (!permanent.IsPresentOnBattlefield) return;
        if (Majik.Core.Cards.CharacteristicContext.For(permanent, this) is not { } ctx) return;
        cc.Power += ability.Power(ctx);
        cc.Toughness += ability.Toughness(ctx);
    }

    /// <summary>
    /// Layer 7c — +1/+1, -1/-1, and -0/-1 counter P/T adjustment
    /// (CR 122.1g). Applied after other 7c effects per CR 613.7 (counters
    /// last). Only meaningful for creatures. SHARED, and deliberately run
    /// OUTSIDE the cache (post cache-lookup) so counter mutation never has to
    /// bump the generation.
    ///   - +1/+1 and -1/-1 both shift power and toughness.
    ///   - -0/-1 (Wall of Roots cost-counter, Phyrexian Furnace's stress
    ///     cycle) shifts only toughness. The named counter type is opaque to
    ///     the +1/+1 / -1/-1 SBA cancellation (CR 704.5q names only that
    ///     pair), so it can stack to lethal-toughness on Wall of Roots
    ///     without being cancelled out.
    /// </summary>
    private static void ApplyCounterPostlude(PermanentCharacteristics chars, Permanent permanent)
    {
        if (chars is not CreatureCharacteristics cc) return;
        var (power, toughness) = permanent.Counters.PowerToughnessShift();
        // CR 613.4c-d — counters apply in 7c, before a switch in 7d: on a row
        // that was switched, what a counter does to power lands on toughness.
        if (cc.Switched) (power, toughness) = (toughness, power);
        cc.Power += power;
        cc.Toughness += toughness;
    }

    /// <summary>
    /// CR 613.8 — Kahn's topological sort within a single layer/sublayer.
    /// Edge: A depends on B (<c>A.DependsOn(B)</c>) ⇒ B must apply before A,
    /// so B has an outgoing edge to A and A's in-degree counts B. Ties broken
    /// by earliest timestamp; same-tick collisions broken by original index
    /// in the group for determinism. If a cycle remains after Kahn drains,
    /// the cycle's members are emitted in timestamp order (then index).
    /// </summary>
    private static IEnumerable<ContinuousEffect> TopoSortByDependencies(IList<ContinuousEffect> group)
    {
        var n = group.Count;
        if (n <= 1)
        {
            foreach (var e in group) yield return e;
            yield break;
        }

        // inDegree[i] = number of effects j in group such that group[i].DependsOn(group[j])
        // (i.e. number of prerequisites of i still unsatisfied).
        var inDegree = new int[n];
        // edges[j] = list of i for which group[i].DependsOn(group[j]) — j unblocks i.
        var edges = new List<int>[n];
        for (var k = 0; k < n; k++) edges[k] = new List<int>();

        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                if (i == j) continue;
                if (group[i].DependsOn(group[j]))
                {
                    edges[j].Add(i);
                    inDegree[i]++;
                }
            }
        }

        // Tie-break: earliest timestamp first; same tick → lowest original index.
        int Compare(int a, int b)
        {
            var c = group[a].Timestamp.CompareTo(group[b].Timestamp);
            return c != 0 ? c : a.CompareTo(b);
        }

        var ready = new List<int>();
        for (var i = 0; i < n; i++)
        {
            if (inDegree[i] == 0) ready.Add(i);
        }

        var emitted = new bool[n];
        var emittedCount = 0;

        while (ready.Count > 0)
        {
            ready.Sort(Compare);
            var next = ready[0];
            ready.RemoveAt(0);
            yield return group[next];
            emitted[next] = true;
            emittedCount++;
            foreach (var dependent in edges[next])
            {
                if (--inDegree[dependent] == 0) ready.Add(dependent);
            }
        }

        if (emittedCount == n) yield break;

        // Cycle fallback — remaining nodes form one or more cycles. CR 613.8
        // says fall back to timestamp order for the cycle members.
        var remaining = new List<int>();
        for (var i = 0; i < n; i++)
        {
            if (!emitted[i]) remaining.Add(i);
        }
        remaining.Sort(Compare);
        foreach (var idx in remaining) yield return group[idx];
    }

    /// <summary>CR 734.1 — while a cost is being paid, the effects whose duration ended with
    /// what was paid (<see cref="Resume"/>); null otherwise.</summary>
    internal List<ContinuousEffect>? EndedSince { get; set; }

    /// <summary>CR 734.1 — what ended <paramref name="effect"/> is undone: it goes on, about the
    /// same objects and with the timestamp it had.</summary>
    internal void Resume(ContinuousEffect effect)
    {
        if (_effects.Contains(effect)) return;
        _effects.Add(effect);
        IndexControl(effect);
        TrackCopyEffect(effect);
        if (StaticCombatPolicy.ReadsDeclaration(effect)) _staticCombatCharacteristics++;
        if (effect is DefinedEffect { EndsOnLossOfControl: true } controlDuration)
            (_controlDurations ??= []).Add(controlDuration);
        if (effect is DefinedStaticEffect { NeedsOrderedTypes: true }) _orderedTypeEffects++;
        if (BloodthirstReplacement.Grants(effect)) _bloodthirstGrants++;
        if (UnleashReplacement.Grants(effect)) _unleashGrants++;
        if (RiotReplacement.Grants(effect)) _riotGrants++;
        NoteStaticGoad(effect);
        NoteBlockRule(effect);
        NoteAttackRule(effect);
        NotePlainCombatRule(effect);
        NoteActivationBan(effect);
        NoteSacrificeRestriction(effect);
        NoteUntapRule(effect);
        NoteTriggerCountRule(effect);
        NoteAbilityTaker(effect);
        NoteAscendEffect(effect);
        if (effect is DefinedEffect { Condition: { } duration })
        {
            duration.Resume();
            CountDuration(duration, 1);
        }
        if (DefinedEffects.GrantOf(effect) is not null) _grantEffects.Add(effect);
        TrackSelfAbilityGrant(effect);
        if (effect is DefinedEffect { Control: { } control } defined) control.Resume(defined);
        BumpGeneration();
    }

    /// <summary>
    /// Drop every effect <paramref name="ended"/> picks: all of them end
    /// together, then each one's teardown runs. A teardown may move an object
    /// (CR 800.4c exiles one), which registers and drops effects of its own, so
    /// none runs while the list is being walked.
    /// </summary>
    private int Drop(Func<ContinuousEffect, bool> ended)
    {
        using var change = ChangeTogether();
        var dropped = new List<ContinuousEffect>();
        _effects.RemoveAll(e =>
        {
            if (!ended(e)) return false;
            dropped.Add(e);
            ForgetControl(e);
            ForgetOrderedTypes(e);
            if (StaticCombatPolicy.ReadsDeclaration(e)) _staticCombatCharacteristics--;
            if (BloodthirstReplacement.Grants(e)) _bloodthirstGrants--;
            if (UnleashReplacement.Grants(e)) _unleashGrants--;
            if (RiotReplacement.Grants(e)) _riotGrants--;
            ForgetStaticGoad(e);
            ForgetBlockRule(e);
            ForgetAttackRule(e);
            ForgetPlainCombatRule(e);
            ForgetActivationBan(e);
            _sacrificeRestrictions?.Remove(e);
            _untapRules?.Remove(e);
            ForgetTriggerCountRule(e);
            _abilityTakers.Remove(e);
            if (e is DefinedEffect { Condition: { } duration }) CountDuration(duration, -1);
            if (e is DefinedEffect { EndsOnLossOfControl: true } controlDuration)
                _controlDurations?.Remove(controlDuration);
            _grantEffects.Remove(e);
            UntrackSelfAbilityGrant(e);
            return true;
        });
        UntrackCopyEffects(dropped);
        EndedSince?.AddRange(dropped);
        if (dropped.Count > 0) BumpGeneration();
        using var control = TransferTogether(dropped.Count > 1 && dropped.Exists(effect => effect is DefinedEffect { Control: not null }));
        foreach (var effect in dropped)
        {
            effect.OnExpired();
            BumpGeneration();
            // Log-only removal surface; these passes do not go through Unregister.
            PublishEffect(effect, added: false);
        }
        return dropped.Count;
    }

    /// <summary>Expire and drop all effects whose duration is "until end of turn".</summary>
    public void ExpireEndOfTurn()
    {
        // CR 514.2 — "until end of turn" effects end in the cleanup step, which
        // undoes e.g. a temporary control swap (Threaten / Act of Treason). A
        // duration of "until <player>'s next turn" replaces it (CR 611.2a).
        Drop(e => e.ExpiresAtEndOfTurn && !e.ExpiresAtControllersNextTurn);
        // Effects dropped → clear opportunistically (bounds growth) and bump.
        _cache.Clear();
        _ptCache.Clear();
        _typesCache.Clear();
        BumpGeneration();
    }

    /// <summary>
    /// CR 611.2a, 800.4m — drop effects that last until <paramref name="controller"/>'s
    /// next turn as it begins, or when it would have begun if that player left.
    /// Effects stamped with <paramref name="turnNumber"/> were created during this turn.
    ///
    /// <para>Fires each dropped effect's <see cref="ContinuousEffect.OnExpired"/>
    /// teardown and publishes a <see cref="ContinuousEffectRemovedEvent"/>,
    /// mirroring <see cref="ExpireEndOfTurn"/>.</para>
    /// </summary>
    internal bool ExpireAtControllersNextTurnStart(Player controller, int turnNumber)
    {
        ArgumentNullException.ThrowIfNull(controller);
        if (_effects.Count == 0 || DropForNextTurnOf(controller, turnNumber) == 0) return false;

        _cache.Clear();
        _ptCache.Clear();
        _typesCache.Clear();
        BumpGeneration();
        return true;
    }

    private int DropForNextTurnOf(Player controller, int turnNumber) =>
        Drop(effect =>
        {
            if (!effect.ExpiresAtControllersNextTurn || !ReferenceEquals(effect.ExpiryController, controller)
                || effect.CreatedOnTurn == turnNumber) return false;
            if (controller.HasLost || !LastsThroughTheirNextTurn(effect)) return true;
            effect.StartNextTurnDuration();
            return false;
        });

    /// <summary>
    /// CR 613.1f, 611.3a — puts the ability objects of every grant on the
    /// permanents that have the ability now, and takes them off the others.
    /// Characteristic mutations call this before returning. Installing or removing an
    /// ability itself changes the board, so another grant may need a further pass.
    /// </summary>
    public void SyncAbilityGrants()
    {
        SyncAbilityGrants(GrantMutation.All);
        CheckStateTriggers();
    }

    private void SyncAbilityGrants(GrantMutation changed)
    {
        if (_grantEffects.Count == 0 || _observing || _syncingAbilityGrants) return;
        _syncingAbilityGrants = true;
        try
        {
            long before;
            do
            {
                before = _generation;
                var otherWrites = OtherEffectsChange();
                var inputs = GrantMutation.None;
                Layers.CharacteristicsView? view = null;
                for (var i = 0; i < _grantEffects.Count; i++)
                {
                    var effect = _grantEffects[i];
                    var grant = DefinedEffects.GrantOf(effect)!;
                    var selector = (Targeting.ViewSelector)((IDefinedEffect)effect).Def.Affects;
                    // Its own later parts use the recipients selected before its type write (CR 613.6).
                    var writes = effect is DefinedStaticEffect { HasLaterBasePowerAndToughness: true }
                        ? OtherEffectsChange(except: effect) : otherWrites;
                    var reads = CanTakeAbilities || (selector.Reads & writes) != 0
                        ? GrantMutation.All : grant.Reads(selector);
                    inputs |= reads;
                    if (changed == GrantMutation.All || (reads & changed) != 0)
                        Sync(effect, grant, ref view);
                }
                _grantInputs = inputs;
                // Giving or retiring an ability can change the next grant's scope.
                changed = GrantMutation.All;
            } while (before != _generation);
        }
        finally
        {
            _desiredBearers?.Clear();
            _syncingAbilityGrants = false;
        }
    }

    // CR 613.8. A counter, tap or spell can affect a grant through a different
    // continuous effect. Only discard a mutation if those effects cannot write
    // any characteristic its selector reads. Unknown effects may write them all.
    private Layers.CharacteristicSet OtherEffectsChange(ContinuousEffect? except = null)
    {
        var writes = Layers.CharacteristicSet.None;
        if (_orderedTypeEffects == 0 && _effects.Count == _grantEffects.Count) return writes;
        foreach (var effect in _effects)
        {
            if (ReferenceEquals(effect, except) || !effect.ChangesCharacteristics || (DefinedEffects.GrantOf(effect) is not null
                && effect is not DefinedStaticEffect { HasLaterBasePowerAndToughness: true })) continue;
            if (effect is not IDefinedEffect defined) return Layers.CharacteristicSet.All;
            foreach (var part in defined.Def.Parts) writes |= part.Changes;
        }
        return writes;
    }

    internal void SyncAbilityGrant(ContinuousEffect effect)
    {
        if (_grantEffects.Contains(effect)) SyncAbilityGrants();
    }

    private void Sync(ContinuousEffect effect, AbilityGrant grant, ref Layers.CharacteristicsView? view)
    {
        // CR 613.8 — the effect of a static ability its permanent has lost does not exist.
        if (!effect.IsLive() || IsLost(effect))
        {
            grant.RevokeAll(keepPhasedBearers: true);
            return;
        }

        var desired = _desiredBearers ??= new(ReferenceEqualityComparer.Instance);
        desired.Clear();
        var data = (IDefinedEffect)effect;
        // Rule 613.8. If a selector asks which abilities the object has, reading its
        // materialized results would feed the grant back into its own selection.
        var layered = data.Def.Affects is Majik.Core.Targeting.ViewSelector selector
            && (selector.Reads & Majik.Core.Layers.CharacteristicSet.Abilities) != 0
            && data.You?.Game is { } game && ReferenceEquals(game.Services.Effects, this)
            ? view ??= Majik.Core.Layers.Legacy.LegacyBoard.Capture(game).Compute() : null;
        switch (data.Def.Affects)
        {
            case Majik.Core.Targeting.SourceSelector:
                Consider(data.Anchor);
                break;
            case Majik.Core.Targeting.AttachedToSelector:
                Consider(data.Anchor?.AttachedTo);
                break;
            default:
                if (grant.Candidates is { } candidates)
                {
                    foreach (var candidate in candidates()) Consider(candidate);
                    break;
                }
                foreach (var player in new LiveScope(data.Anchor, data.You, this).Players)
                {
                    var cards = player.Zones.Battlefield.CardsView;
                    for (var i = 0; i < cards.Count; i++)
                        if (cards[i] is Permanent candidate) Consider(candidate);
                }
                break;
        }
        grant.Reconcile(desired);

        void Consider(Permanent? permanent)
        {
            if (permanent is null) return;
            if (!permanent.IsPresentOnBattlefield
                && (permanent.IsPhasedOut || effect is not DefinedStaticEffect { SelfGrant: not null })) return;
            if (layered is null)
            {
                if (!effect.AppliesTo(permanent)) return;
            }
            else
            {
                if (!layered.TryGet(permanent.Ref, out var row)) return;
                var held = false;
                foreach (var ability in row.Abilities)
                    if (ReferenceEquals(ability.Def, grant.Ability.Def) && ability.Since == effect.Timestamp)
                    {
                        held = true;
                        break;
                    }
                if (!held) return;
            }
            // CR 613.7 — "loses all abilities" takes what is earlier; a later grant stays.
            if (LatestRemovalOf(permanent) is { } removed
                && (grant.IsCopiedValue || removed.CompareTo(effect.Timestamp) > 0)) return;
            desired.Add(permanent);
        }
    }

    /// <summary>
    /// CR 613.1f, 707.2 — where each keyword and ability of <paramref name="permanent"/>
    /// comes from, as the layers have it now: native (its copiable values: printed, or
    /// copied) or added by an effect, with the object that effect came from. The
    /// keywords are answered by the pass that works them out
    /// (<see cref="KeywordSet.Applying"/>); the ability objects by the grant that put
    /// each on the permanent. A grant a copy effect makes is native (CR 707.2); a
    /// keyword object a grant adds takes its keyword's origin, so a keyword printed
    /// and granted is native.
    /// </summary>
    public AbilityOrigins OriginsOf(Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        var keywords = Compute(permanent).Keywords.Added;
        Dictionary<IAbility, AbilityOrigin>? objects = null;
        foreach (var effect in _effects)
        {
            if (effect is DefinedStaticEffect { IsOwnSymbolEffect: true }) continue;
            if (DefinedEffects.GrantOf(effect) is not { IsCopiedValue: false, IsUnderOwnSymbol: false } grant) continue;
            foreach (var ability in grant.On(permanent))
            {
                var origin = ability is KeywordAbility keyword
                    ? (keywords.TryGetValue(keyword.Keyword, out var added) ? added : null)
                    : effect.Origin;
                if (origin is null) continue;
                (objects ??= new(ReferenceEqualityComparer.Instance)).TryAdd(ability, origin);
            }
        }
        return new AbilityOrigins(keywords, (IReadOnlyDictionary<IAbility, AbilityOrigin>?)objects ?? AbilityOrigins.None.Objects);
    }

    /// <summary>The ability objects on <paramref name="permanent"/> that grants put there.</summary>
    internal HashSet<IAbility>? GrantedAbilityObjects(Permanent permanent, bool includeCopied = true)
    {
        HashSet<IAbility>? granted = null;
        foreach (var effect in _effects)
        {
            if (DefinedEffects.GrantOf(effect) is not { } grant || (!includeCopied && grant.IsCopiedValue)) continue;
            if (grant.On(permanent) is not { Count: > 0 } abilities) continue;
            (granted ??= new(ReferenceEqualityComparer.Instance)).UnionWith(abilities);
        }
        return granted;
    }

    /// <summary>
    /// CR 101.1, 509.1a, 613.11 — one plus the live additional blocking permissions,
    /// or null for any number of attackers.
    /// </summary>
    public long? BlockingCapacity(Permanent blocker)
    {
        ArgumentNullException.ThrowIfNull(blocker);
        long capacity = 1;
        foreach (var effect in _effects)
        {
            if (effect.Layer != Layer.Rules
                || DefinedEffects.RuleOf(effect) is not RuleChange.BlockCapacity rule
                || effect is not IDefinedEffect data
                || !IsInForce(effect) || !effect.AppliesTo(blocker)) continue;
            if (rule.Additional is not { } additional) return null;
            // CR 107.1b — a negative quantity cannot reduce the number of additional blocks.
            capacity += Math.Max(0, LiveDefinition.Evaluate(additional, new LiveScope(data.Anchor, data.You, this)));
        }
        return capacity;
    }

    internal int BlockEachAttackerRequirements(Permanent blocker)
    {
        var count = 0;
        foreach (var effect in _effects)
            if (effect.Layer == Layer.Rules && DefinedEffects.RuleOf(effect) is RuleChange.MustBlockEachAttacker
                && IsInForce(effect) && effect.AppliesTo(blocker)) count++;
        return count;
    }

    /// <summary>CR 509.1b, 613.11 — the tightest live cap, read before a defender declares blockers.</summary>
    internal int? MaxBlockers(Permanent attacker)
    {
        if (_blockerLimits is not { Count: > 0 } limits) return null;
        int? maximum = null;
        foreach (var (effect, limit) in limits)
        {
            if (maximum is { } current && current <= limit
                || !IsInForce(effect) || !DefinedEffects.PicksAtDeclaration(effect, this, attacker)) continue;
            if (limit == 1) return 1;
            maximum = limit;
        }
        return maximum;
    }

    /// <summary>
    /// CR 509.1b — the restriction between the two creatures that forbids <paramref name="blocker"/> from blocking
    /// <paramref name="attacker"/>, or null when none does. The rule's selector picks the affected creature (the attacker or
    /// the blocker); its filter is read against the creature on the other side as both are now (CR 613.4), with the rule's
    /// source as its source. Restrictions intersect: any one that forbids the pair forbids it. It is asked as blockers are
    /// declared and never again (CR 509.1h): a creature already blocking stays blocking. It builds no text: the refusal is
    /// worded by <see cref="Combat.BlockRefusal.Describe"/> when it is reported.
    /// </summary>
    internal ContinuousEffect? ForbiddenBlock(Permanent attacker, Permanent blocker)
    {
        if (_blockPairRules is not { Count: > 0 } rules) return null;
        for (var i = 0; i < rules.Count; i++)
        {
            var (effect, data, rule, onItsAnchor) = rules[i];
            var (affected, other) = rule.Affected == BlockSide.Attacker ? (attacker, blocker) : (blocker, attacker);
            // Whose rule it is comes first: a rule of another creature is passed over before its ability is checked
            // (IsLive reads the creature's abilities) or the other creature's characteristics are read.
            if (onItsAnchor && !ReferenceEquals(data.Anchor, affected)) continue;
            if (!DefinedEffects.PicksAtDeclaration(effect, this, affected) || !IsInForce(effect)
                || !LiveDefinition.Matches(rule.Other, new LiveScope(data.Anchor, data.You, this)
                {
                    AtDeclaration = true,
                    DefendingPlayer = blocker.Controller,
                    CombatOpponent = other.Controller,
                }, other)) continue;
            return effect;
        }
        return null;
    }

    /// <summary>CR 508.1c, 508.5 — the rule forbidding this attack as it is declared, if any. A forecast of the
    /// attacker's next turn (<paramref name="afterCleanup"/>) passes over what will have ended by then.</summary>
    internal ContinuousEffect? ForbiddenAttack(Permanent attacker, object defender, bool afterCleanup = false)
    {
        if (_attackPairRules is not { Count: > 0 } rules) return null;
        var answers = new AttackAnswers();
        foreach (var rule in rules)
        {
            if (afterCleanup && OverByTheNextTurnOf(rule.Effect, attacker.Controller)) continue;
            if (AttackRuleApplies(rule, attacker, afterCleanup)
                && ForbiddenAttack(rule, attacker, defender, ref answers, remember: false))
                return rule.Effect;
        }
        return null;
    }

    /// <summary>CR 508.1c, 802.3a — filter one offer. Each rule reads a plain condition once or a
    /// defending-player condition once per player, even if several permanents share that player.</summary>
    internal IReadOnlyList<object> AllowedAttackDefenders(Permanent attacker, IReadOnlyList<object> defenders)
    {
        if (_attackPairRules is not { Count: > 0 } rules) return defenders;
        List<object>? allowed = null;
        foreach (var rule in rules)
        {
            if (!AttackRuleApplies(rule, attacker)) continue;
            var candidates = (IReadOnlyList<object>?)allowed ?? defenders;
            var answers = new AttackAnswers();
            var kept = 0;
            for (var i = 0; i < candidates.Count; i++)
            {
                var defender = candidates[i];
                if (ForbiddenAttack(rule, attacker, defender, ref answers, remember: true))
                {
                    if (allowed is not null) continue;
                    allowed = new List<object>(defenders.Count);
                    for (var j = 0; j < i; j++) allowed.Add(defenders[j]);
                    continue;
                }
                if (allowed is not null)
                {
                    if (kept < allowed.Count) allowed[kept] = defender;
                    else allowed.Add(defender);
                }
                kept++;
            }
            if (allowed is not null) allowed.RemoveRange(kept, allowed.Count - kept);
            if (kept == 0) break;
        }
        return (IReadOnlyList<object>?)allowed ?? defenders;
    }

    // CR 514.2, 611.2a. It ends in this turn's cleanup, or as that player's next turn begins.
    private static bool OverByTheNextTurnOf(ContinuousEffect effect, Player? attacking) => effect.ExpiresAtEndOfTurn
        || effect.ExpiresAtControllersNextTurn && ReferenceEquals(effect.ExpiryController, attacking) && !LastsThroughTheirNextTurn(effect);

    private static bool LastsThroughTheirNextTurn(ContinuousEffect effect) =>
        effect is DefinedEffect { Def.Duration: var duration } && duration == DurationDef.DuringTheirNextTurn;

    private bool AttackRuleApplies(in AttackPairRule rule, Permanent attacker, bool afterCleanup = false) =>
        (!rule.OnItsAnchor || ReferenceEquals(rule.Data.Anchor, attacker))
        && IsInForce(rule.Effect)
        && (rule.Effect is DefinedEffect created && rule.Rule.Protects != AttackProtection.Any
            ? ResolvedAttackRuleApplies(created, rule.Data.You, attacker, afterCleanup)
            : DefinedEffects.PicksAtDeclaration(rule.Effect, this, attacker));

    private bool ResolvedAttackRuleApplies(DefinedEffect effect, Player? you, Permanent attacker, bool afterCleanup)
    {
        if (!afterCleanup && LastsThroughTheirNextTurn(effect) && effect.NextTurnDuration is not null) return false;
        if (effect.Rule?.AttackerController is { } controller && attacker.Controller?.Ref != controller) return false;
        return effect.Anchor is { } exact ? ReferenceEquals(attacker, exact)
            : LiveDefinition.Picks(effect.Def.Affects, new LiveScope(null, you, this) { AtDeclaration = true }, attacker);
    }

    private static AttackedKinds KindAttacked(object defender) => defender switch
    {
        Player => AttackedKinds.Player,
        Permanent { IsBattle: true } => AttackedKinds.Battle,
        Permanent permanent when permanent.IsEffectivePlaneswalker() => AttackedKinds.Planeswalker,
        _ => 0,
    };

    private bool ForbiddenAttack(
        in AttackPairRule rule, Permanent attacker, object defender, ref AttackAnswers answers, bool remember)
    {
        if ((rule.Rule.Attacked & KindAttacked(defender)) == 0) return false;
        if (rule.Rule.Protects != AttackProtection.Any)
        {
            var attackedPlayer = defender is Permanent permanent ? permanent.Controller : defender as Player;
            if (attackedPlayer is null || attackedPlayer.Ref != rule.Data.You?.Ref) return false;
        }
        if (rule.Rule.When is ObjectFilter.AnyObject) return true;
        var player = rule.ReadsPlayer ? CreatureAttacksEvent.DefendingPlayerOf(defender) : null;
        if (rule.ReadsPlayer && player is null) return false;
        if (remember && answers.TryGet(player, out var known)) return known;
        var result = LiveDefinition.Matches(rule.Rule.When,
            new LiveScope(rule.Data.Anchor, rule.Data.You, this) { AtDeclaration = true, DefendingPlayer = player }, attacker);
        if (remember) answers.Add(player, result);
        return result;
    }

    // One rule in one offer. The facade seats up to five players. A larger
    // engine-only table can spill without imposing a per-pair allocation.
    [InlineArray(5)]
    private struct AttackAnswerSlots
    {
        private (Player? Player, bool Forbidden) _first;
    }

    private struct AttackAnswers
    {
        private AttackAnswerSlots _slots;
        private int _count;
        private Dictionary<Player, bool>? _overflow;

        public bool TryGet(Player? player, out bool forbidden)
        {
            for (var i = 0; i < _count; i++)
                if (ReferenceEquals(_slots[i].Player, player))
                {
                    forbidden = _slots[i].Forbidden;
                    return true;
                }
            forbidden = false;
            return player is not null && _overflow?.TryGetValue(player, out forbidden) == true;
        }

        public void Add(Player? player, bool forbidden)
        {
            if (_count < 5) _slots[_count++] = (player, forbidden);
            else if (player is not null) (_overflow ??= new(ReferenceEqualityComparer.Instance)).Add(player, forbidden);
        }
    }

    // CR 613.11: all matches select the same characteristic, regardless of timestamp.
    internal bool AssignsByToughness(Permanent creature)
    {
        if (_assignsByToughness is not { Count: > 0 } rules) return false;
        foreach (var effect in rules)
            if (DefinedEffects.PicksAtDeclaration(effect, this, creature) && IsInForce(effect)) return true;
        return false;
    }

    internal bool CanIgnoreDefender(Permanent creature)
    {
        if (_defenderPermissions is not { Count: > 0 } permissions) return false;
        foreach (var effect in permissions)
            if (DefinedEffects.PicksAtDeclaration(effect, this, creature) && IsInForce(effect)) return true;
        return false;
    }

    /// <summary>
    /// Whether a live rule forbids this creature from attacking, blocking or being blocked (CR 508.1c, 509.1b).
    /// </summary>
    public bool HasRestriction(Creature creature, CombatRestriction restriction) =>
        HasRestriction((Permanent)creature ?? throw new ArgumentNullException(nameof(creature)), restriction);

    /// <summary>
    /// <see cref="Permanent"/> overload of
    /// <see cref="HasRestriction(Creature, CombatRestriction)"/>: an animated
    /// non-Creature combatant (a manland, an earthbended land) is checked for
    /// every restriction a creature is, the predicate family (Ensnaring Bridge)
    /// included, with its power read through the layers (#4352).
    /// </summary>
    public bool HasRestriction(Permanent permanent, CombatRestriction restriction)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        var single = default(DeclarationAnswers);
        return Restricted(permanent, restriction, ref single);
    }

    /// <summary>CR 508.1c — whether an effect that still lasts on its controller's next turn stops
    /// <paramref name="attacker"/> from attacking anyone.</summary>
    internal bool CannotAttackNextTurn(Permanent attacker)
    {
        var single = default(DeclarationAnswers);
        return Restricting(attacker, CombatRestriction.CannotAttack, ref single, nextTurn: true) is not null;
    }

    // The same question inside one offer of a declaration, which shares what its conditions have read (#6269).
    internal bool HasRestriction(Permanent permanent, CombatRestriction restriction, ref DeclarationAnswers answers) =>
        Restricted(permanent, restriction, ref answers);

    /// <summary>How many times the selector of a printed "can't attack, block or be blocked", with its condition if it has
    /// one, has been read from the game. An offer reads it once for each creature it asks about, and one that asks only
    /// about a player once for that player (<see cref="DeclarationAnswers"/>, #6269).</summary>
    internal long RuleSelectorReads => _ruleSelectorReads;

    private long _ruleSelectorReads;

    /// <summary>The first live rule that forbids it, for the words of a refusal; null when none does.</summary>
    internal ContinuousEffect? Restriction(Permanent permanent, CombatRestriction restriction)
    {
        var single = default(DeclarationAnswers);
        return Restricting(permanent, restriction, ref single);
    }

    private bool Restricted(Permanent permanent, CombatRestriction restriction, ref DeclarationAnswers answers) =>
        Restricting(permanent, restriction, ref answers) is not null;

    // #4352 — any permanent: a land animated into a creature is restricted like any other creature (CR 508.1c, 509.1b).
    private ContinuousEffect? Restricting(Permanent permanent, CombatRestriction restriction, ref DeclarationAnswers answers,
        bool nextTurn = false)
    {
        if (_plainCombatRules is not { Count: > 0 } rules) return null;
        var change = RuleEffects.ChangeFor(restriction);
        for (var i = 0; i < rules.Count; i++)
        {
            var (effect, data, forbids, only) = rules[i];
            if (only is not null && !ReferenceEquals(only, permanent) || forbids != change) continue;
            if (nextTurn && OverByTheNextTurnOf(effect, permanent.Controller)) continue;
            // Match a selector before checking its source ability, when it has one.
            if (effect is DefinedStaticEffect { Rule.UsesSelector: true } or DefinedEffect { Rule.UsesSelector: true }
                ? Selects(data, permanent, ref answers) && IsInForce(effect)
                : IsInForce(effect) && effect.AppliesTo(permanent)) return effect;
        }
        return null;
    }

    // CR 508.1c, 509.1b, 613.11: a printed rule picks the creature with a selector, whose condition ("as long as you
    // control ...") is read as the game is now and with the settled characteristics (LiveScope.AtDeclaration).
    private bool Selects(IDefinedEffect data, Permanent permanent, ref DeclarationAnswers answers) =>
        answers.Picks(data.Def.Affects,
            new LiveScope(data.Anchor, data.You, this) { AtDeclaration = true }, permanent, ref _ruleSelectorReads);

    /// <summary>
    /// CR 305.7 — true while an effect sets <paramref name="permanent"/>'s land
    /// subtypes to a basic land type (Blood Moon, Magus of the Moon, Harbinger
    /// of the Seas, Spreading Seas): the land loses every ability generated
    /// from its rules text and its old land types, and has only the intrinsic
    /// mana ability of each basic land type it now has (CR 305.6). Everything
    /// that lists a land's abilities reads this: its mana abilities
    /// (<see cref="EffectiveManaAbilities"/>), the activated abilities a
    /// player is offered and may activate, and its triggered abilities. The
    /// abilities come back when the effect ends.
    /// </summary>
    public bool LosesRulesTextAbilities(Permanent permanent)
    {
        ArgumentNullException.ThrowIfNull(permanent);
        foreach (var e in _abilityTakers)
        {
            if (e is not IDefinedEffect data || !SetsLandTypes(data.Def)) continue;
            if (!Applies(e, permanent, TypeLayerAt(permanent))) continue;
            return true;
        }
        return false;
    }

    private static bool SetsLandTypes(Majik.Core.Layers.ContinuousEffectDef def)
    {
        foreach (var part in def.Parts)
            if (part is Majik.Core.Layers.LayerPart.Type { Change: Majik.Core.Layers.TypeChange.SetLandSubtypes }) return true;
        return false;
    }

    // CR 613.1a: characteristics supplied by the winning copy, before any later layer runs.
    internal static Majik.Core.Layers.ObjectCharacteristics? CopyLayerValues(Card card) =>
        card is Permanent { ActiveEffects: { } service } p
            && CopyGifts.Latest(service, p)?.Def.Parts[0] is Majik.Core.Layers.LayerPart.Copy copy
                ? copy.Spec.Values : null;

    /// <summary>The card types the layers start from (CR 613.1), for the filter of
    /// an effect of layer 4 or earlier (<see cref="LiveScope.BeforeTypeLayer"/>).</summary>
    internal static bool SeedHasType(Card card, Majik.Core.Cards.Types.CardType type) =>
        card is Permanent { IsFaceDown: true }
            ? type == Majik.Core.Cards.Types.CardType.Creature
            : CopyLayerValues(card)?.Types.Contains(type) ?? card.CardTypes.Contains(type);

    /// <summary><see cref="SeedHasType"/> for a subtype.</summary>
    internal static bool SeedHasSubtype(Card card, Majik.Core.Cards.Types.CardSubtype subtype) =>
        card is not Permanent { IsFaceDown: true }
        && (CopyLayerValues(card)?.Subtypes.Contains(subtype) ?? card.Subtypes.Contains(subtype));

    internal static bool SeedHasSupertype(Card card, Majik.Core.Cards.Types.CardSupertype supertype) =>
        card is not Permanent { IsFaceDown: true }
        && (CopyLayerValues(card)?.Supertypes.Contains(supertype) ?? card.Supertypes.Contains(supertype));
    internal bool ForbidsEnchanting(Permanent host, bool entering) =>
        _effects.Any(effect => DefinedEffects.RuleOf(effect) is Majik.Core.Layers.RuleChange.CantBeEnchanted rule
            && (entering || !rule.KeepsExisting) && IsInForce(effect) && effect.AppliesTo(host));

    internal bool HasSacrificeRestrictions => _sacrificeRestrictions is { Count: > 0 };

    internal bool ForbidsSacrificing(Permanent permanent)
    {
        if (_sacrificeRestrictions is not { } restrictions) return false;
        foreach (var effect in restrictions)
            if (IsInForce(effect) && effect.AppliesTo(permanent)) return true;
        return false;
    }

    /// <summary>CR 101.2 — true while a live <see cref="RuleEffects.StaticVentureLimit"/> of an
    /// opponent of <paramref name="player"/> applies.</summary>
    internal bool LimitsVentures(Player player)
    {
        foreach (var e in _effects)
            if (DefinedEffects.RuleOf(e) is Majik.Core.Layers.RuleChange.VentureOnceEachTurn && IsInForce(e)
                && e is DefinedStaticEffect { Anchor.Controller: { } controller } && controller != player)
                return true;
        return false;
    }

    /// <summary>CR 101.2, 701.23f. The smallest limit on which library cards this player may search.</summary>
    internal int? LibrarySearchLimit(Player searcher)
    {
        int? topCards = null;
        foreach (var effect in _effects)
        {
            if (DefinedEffects.RuleOf(effect) is not RuleChange.LimitLibrarySearch rule
                || effect is not DefinedStaticEffect { Anchor.Controller: { } controller }
                || rule.OpponentsOnly && (controller == searcher || searcher.Game?.AreOpponents(searcher.Id, controller.Id) == false)
                || !IsInForce(effect)) continue;
            if (rule.TopCards == 0) return 0;
            topCards = Math.Min(topCards ?? int.MaxValue, rule.TopCards);
        }
        return topCards;
    }

    /// <summary>CR 305.2a. Add all live land-play permissions belonging to this player.</summary>
    internal int AdditionalLandPlays(Player player)
    {
        var additional = 0;
        foreach (var effect in _effects)
            if (effect is DefinedStaticEffect { Anchor.Controller: { } controller } && controller == player
                && DefinedEffects.RuleOf(effect) is RuleChange.AdditionalLandPlay && IsInForce(effect))
                additional++;
        return additional;
    }

    /// <summary>CR 106.4, 500.4. The unspent colors that an active rule lets this player keep.</summary>
    internal int RetainedManaColors(Player player)
    {
        var colors = 0;
        foreach (var effect in _effects)
            if (effect is DefinedStaticEffect { Anchor.Controller: { } controller } && controller == player
                && DefinedEffects.RuleOf(effect) is RuleChange.RetainMana retain && IsInForce(effect))
                colors |= 1 << (int)retain.Color;
        return colors;
    }

    /// <summary>CR 702.122a — true while a live <see cref="RuleEffects.StaticCantCrew"/> effect reaches
    /// <paramref name="permanent"/>, which then can't be tapped to pay a crew cost.</summary>
    internal bool CantCrew(Permanent permanent)
    {
        foreach (var e in _effects)
            if (DefinedEffects.RuleOf(e) is Majik.Core.Layers.RuleChange.CantCrew && IsInForce(e) && e.AppliesTo(permanent))
                return true;
        return false;
    }

    /// <summary>
    /// CR 205.4 / CR 613.1d — current (effective) supertype set of a
    /// permanent after the copy (1) and type-changing (4) layers, including a granted
    /// one (<see cref="TypeEffects.GrantSupertype(Permanent, CardSupertype)"/>, the
    /// Ring-bearer "is legendary" clause). The legend-rule and other
    /// supertype-sensitive SBAs read through this so a granted Legendary is
    /// honoured and revoked with the granting effect. Inside a layer pass the
    /// read stops at layer 4, as <see cref="EffectiveTypes"/> does.
    /// </summary>
    public IReadOnlySet<Majik.Core.Cards.Types.CardSupertype> EffectiveSupertypes(Permanent perm)
    {
        if (perm == null) throw new ArgumentNullException(nameof(perm));
        return SupertypesForRead(perm);
    }

    /// <summary>The current name after copy and text effects (Rules 613.1a, 613.1c).</summary>
    public string EffectiveName(Permanent perm) => EffectiveNames(perm).Display;

    // Most games have only printed names and ordinary copy effects. A text effect
    // (Rule 123.6c), or a custom layer-one effect, needs the ordered name layers.
    private bool _hasNameLayerEffect;

    internal ObjectNames EffectiveNames(Permanent perm)
    {
        if (_hasNameLayerEffect)
        {
            if (_cache.TryGetValue(perm, out var full) && full.gen == _generation) return full.chars.Names;
            if (EnterPass(perm, PassKind.Names))
            {
                try { return CharacteristicsThrough(perm, Layer.Text).Names; }
                finally { ExitPass(perm, PassKind.Names); }
            }
        }
        return perm.IsFaceDown ? default
            : Definitions.SelectedFaces.CopyOn(perm)?.Values.Names ?? CardNames.Printed(perm);
    }

    /// <summary>
    /// CR 707.2 / CR 202.3 — current (effective) MANA COST string of a
    /// permanent after the copy-effect pass (mana value is derived from it).
    /// Mirrors <see cref="EffectiveName"/>; a clone reports the copied source's
    /// mana cost.
    /// </summary>
    public string EffectiveManaCost(Permanent perm)
    {
        if (perm == null) throw new ArgumentNullException(nameof(perm));
        return Compute(perm).ManaCost;
    }

    /// <summary>
    /// CR 205.3 / CR 613.1d — the subtypes of <paramref name="perm"/> after the
    /// copy (1) and type-changing (4) layers, so a granted or set subtype (a
    /// "becomes a Dragon" effect, Blood Moon's Mountain, a copy's creature
    /// types) is honoured. Subtypes are settled by layer 4 (CR 613.1d), so like
    /// <see cref="EffectiveTypes"/> the read stops there: an effect of a later
    /// layer ("other Elves you control get +1/+1", layer 7c) may ask it about
    /// the object it is deciding on without re-entering its own pass (CR 613.8).
    /// </summary>
    public IReadOnlySet<Majik.Core.Cards.Types.CardSubtype> EffectiveSubtypes(Permanent perm)
    {
        if (perm == null) throw new ArgumentNullException(nameof(perm));
        return TypeLine(perm).subtypes;
    }

    /// <summary>
    /// CR 613.1f / 613.8 — the EFFECTIVE keyword set of a creature after the
    /// Layer-6 (ability-adding/removing) pass, computed WITHOUT running the
    /// Layer-7 P/T pass. Used by keyword-gated anthems
    /// (<see cref="Majik.Core.Effects.PtEffects.Lord"/> with a <c>matchingKeyword</c>):
    /// "Other creatures you control with flying get +1/+1" reads each
    /// candidate's POST-Layer-6 keywords (so a creature GRANTED flying counts)
    /// to decide whether the Layer-7c boost applies.
    ///
    /// <para>This deliberately applies ONLY effects in layers up to and
    /// including <see cref="Layer.Abilities"/> (6). Keyword-affecting effects
    /// never live above Layer 6, so the result is identical to
    /// <c>Compute(creature).Keywords</c> for keyword purposes — but excluding
    /// the Layer-7c anthems is what makes this call RE-ENTRANCY-SAFE: a
    /// keyword-gated anthem's <see cref="ContinuousEffect.AppliesTo(Creature)"/>
    /// invokes this method, and were the full pipeline used it would recurse
    /// back through that same anthem's <c>AppliesTo</c> for the same creature.
    /// The CR 613.8 dependency (Layer-7c anthem depends on Layer-6 keyword
    /// grants) is respected because Layer 6 is fully applied here before the
    /// anthem in Layer 7c reads the result.</para>
    ///
    /// <para>Honours Layer-6 strips (Humility-class) and grant reconciliation
    /// exactly as <see cref="Compute(Permanent)"/> does: it shares
    /// <see cref="SyncAbilityGrants"/> and
    /// <see cref="IsLost"/>. Kept only for the object's own full pass, whose
    /// layer 7 effects ask once each; a read from outside is one bounded pass
    /// over the active effects.</para>
    /// </summary>
    public IReadOnlySet<string> EffectiveKeywords(Permanent creature)
    {
        if (creature == null) throw new ArgumentNullException(nameof(creature));
        if (!creature.Counters.HasAny && IndependentTokenSnapshot(creature, Layer.Abilities) is { } spec
            && spec.ExceptionKeywords.IsEmpty && !spec.Values.Abilities.Any(static ability => ability.Def.NameAsKeyword is not null))
            return System.Collections.Immutable.ImmutableHashSet<string>.Empty;

        var own = OnlyLaterPassesOf(creature, PassKind.Full);
        if (own && _passKeywords is { Values: { } known } kept && kept.Generation == _generation
            && ReferenceEquals(kept.Of, creature)) return known;
        // CR 613.8. A grant gated on its own keyword must not see the keyword
        // it materialized on the preceding pass as a printed ability.
        if (!EnterPass(creature, PassKind.Keywords))
            return SeedPrintedCharacteristics(creature, SelfGrantedKeywords(creature)).Keywords;
        try
        {
            var generation = _generation;
            var keywords = EffectiveKeywordsCore(creature);
            KeywordPasses++;
            if (own) _passKeywords = (generation, creature, keywords);
            return keywords;
        }
        finally { ExitPass(creature, PassKind.Keywords); }
    }

    private IReadOnlySet<string> EffectiveKeywordsCore(Permanent creature)
    {
        var chars = SeedPrintedCharacteristics(creature, SelfGrantedKeywords(creature));
        var counters = KeywordCounters.On(creature);

        // CR 613.11. Static goad uses the rule registry and adds no layer work
        // to the keyword reads made while scoring each defender.
        if (_effects.Count == 0 || _effects.Count == _staticGoads?.Count)
        {
            counters.ApplyRest(chars);
            return chars.Keywords;
        }

        var typeLayer = TypeLayerAt(creature);
        var applicable = CharacteristicEffectsOn(creature, typeLayer, Layer.Abilities);

        var byLayer = typeLayer is null
            ? applicable.GroupBy(e => e.GrantsAbilitiesBeforeItsLayer ? Layer.Abilities : e.Layer).OrderBy(g => g.Key)
            : applicable.Select(e => (Layer: e.GrantsAbilitiesBeforeItsLayer ? Layer.Abilities : e.Layer, Effect: e))
                .Concat(applicable.Where(e => e.Layer == Layer.Type && e.GrantsAbilitiesBeforeItsLayer)
                    .Select(e => (Layer: Layer.Type, Effect: e)))
                .GroupBy(step => step.Layer, step => step.Effect).OrderBy(g => g.Key);

        foreach (var group in byLayer)
        {
            if (group.Key == Layer.Type && typeLayer is not null)
            {
                typeLayer.Apply(creature, chars);
                continue;
            }
            foreach (var effect in TopoSortByDependencies(group.ToList()))
            {
                if (group.Key == Layer.Abilities) counters.ApplyBefore(chars, effect.Timestamp);
                effect.ApplyIn(group.Key, chars);
            }
        }

        counters.ApplyRest(chars);
        return chars.Keywords;
    }

    /// <summary>
    /// CR 105.3 / CR 613.1e — the EFFECTIVE colour set of a permanent after the
    /// Layer-5 (colour-changing) pass, computed WITHOUT running Layer 6 / 7.
    /// Mirrors <see cref="EffectiveKeywords"/>: colour-affecting effects never
    /// live above Layer 5, so the result is identical to
    /// <c>Compute(perm).Colors</c> for colour purposes — but stopping at Layer 5
    /// is what makes this call RE-ENTRANCY-SAFE for a Layer-6/7c effect that
    /// gates on the permanent's colour.
    ///
    /// <para>The use case is a colour-conditional Layer-6/7c boost — Steel of
    /// the Godhead ("As long as enchanted creature is white …" / "… is
    /// blue …"). Its <see cref="ContinuousEffect.AppliesTo(Creature)"/> must
    /// read the creature's POST-Layer-5 colour to decide whether the boost
    /// applies; calling <see cref="Permanent.GetEffectiveColors"/> there would
    /// re-enter the full <see cref="Compute(Permanent)"/> for the SAME permanent
    /// and recurse back through that boost's <c>AppliesTo</c>. Applying only
    /// layers ≤ <see cref="Layer.Color"/> here respects the CR 613.8 dependency
    /// (the colour-gated Layer-6/7c effect depends on the Layer-5 colour pass)
    /// without the recursion. Kept only for the object's own later passes,
    /// whose effects ask once each; a read from outside is a single bounded
    /// pass over the active effects.</para>
    /// </summary>
    public IReadOnlySet<Majik.Core.ValueObjects.ManaColor> EffectiveColors(Permanent perm)
    {
        if (perm == null) throw new ArgumentNullException(nameof(perm));
        var own = OnlyLaterPassesOf(perm, PassKind.Keywords);
        if (own && _passColors is { Values: { } known } kept && kept.Generation == _generation
            && ReferenceEquals(kept.Of, perm)) return known;
        if (!EnterPass(perm, PassKind.Colors)) return SeedPrintedCharacteristics(perm).Colors;
        try
        {
            var generation = _generation;
            var colors = EffectiveColorsCore(perm);
            ColorPasses++;
            if (own) _passColors = (generation, perm, colors);
            return colors;
        }
        finally { ExitPass(perm, PassKind.Colors); }
    }

    // CR 613.6, 613.8 — what the effects of a later layer read of the object their pass is for: its colors are settled by
    // layer 5 and, for layer 7, its keywords by layer 6, so every effect that asks in one generation gets the same answer.
    // One object is enough: a pass is for one, and its next pass (keywords, then power) follows it.
    private (long Generation, Permanent? Of, IReadOnlySet<Majik.Core.ValueObjects.ManaColor>? Values) _passColors;
    private (long Generation, Permanent? Of, IReadOnlySet<string>? Values) _passKeywords;

    /// <summary>How many color passes (layers 1-5) have run.</summary>
    internal int ColorPasses { get; private set; }

    /// <summary>How many keyword passes (layers 1-6) have run.</summary>
    internal int KeywordPasses { get; private set; }

    // Whether a pass is running and every one is this object's own full pass or its pass of kind "also". Inside another
    // object's pass, or an earlier layer's, an answer can hold a fallback for a read that came back to it.
    private bool OnlyLaterPassesOf(Permanent permanent, PassKind also)
    {
        if (t_passes is not { Count: > 0 } || _syncingAbilityGrants) return false;
        foreach (var (service, of, kind) in t_passes)
            if (!ReferenceEquals(service, this) || !ReferenceEquals(of, permanent) || kind != PassKind.Full && kind != also) return false;
        return true;
    }

    private IReadOnlySet<Majik.Core.ValueObjects.ManaColor> EffectiveColorsCore(Permanent perm)
    {
        var chars = SeedPrintedCharacteristics(perm);

        if (_effects.Count == 0) return chars.Colors;

        // CR 613.6 — no strip filter: an effect that applies before layer 6
        // applies even if that layer then removes the ability generating it.
        var typeLayer = TypeLayerAt(perm);
        var applicable = CharacteristicEffectsOn(perm, typeLayer, Layer.Color);

        var byLayer = !applicable.Exists(ContinuesInColor)
            ? applicable.GroupBy(e => (int)e.Layer).OrderBy(g => g.Key)
            : applicable.Select(e => (Layer: (int)e.Layer, Effect: e)).Concat(ColorContinuations(applicable))
                .GroupBy(step => step.Layer, step => step.Effect).OrderBy(g => g.Key);

        foreach (var group in byLayer)
        {
            if (group.Key == (int)Layer.Type && typeLayer is not null)
            {
                typeLayer.Apply(perm, chars);
                continue;
            }
            foreach (var effect in TopoSortByDependencies(group.ToList()))
            {
                effect.ApplyIn((Layer)group.Key, chars);
            }
        }

        return chars.Colors;
    }

    // CR 613.6: a transformation reads its recipients in layer 4 and sets color in layer 5.
    private static bool ContinuesInColor(ContinuousEffect effect) => effect is DefinedStaticEffect { HasLaterColor: true };

    private static IEnumerable<(int Layer, ContinuousEffect Effect)> ColorContinuations(IEnumerable<ContinuousEffect> effects) =>
        effects.Where(ContinuesInColor).Select(e => ((int)Layer.Color, e));

    /// <summary>
    /// CR 613.1a-d / 613.8 — the card types of <paramref name="perm"/> after the
    /// copy (1) and type-changing (4) layers, computed WITHOUT running layers 5-7
    /// and without reconciling ability grants (#4352).
    ///
    /// <para>This is the read for "is this object a creature?" asked by anything
    /// that is itself part of a later layer: an anthem or a pump deciding whether
    /// it applies (layer 7c), or a group ability grant ("creatures you control
    /// with +1/+1 counters on them have …", layer 6) deciding its bearers. Under
    /// CR 613.8 such an effect depends on the type-changing effects, which
    /// therefore apply first; the layer-4 result is exactly what it needs.
    /// Reading the full <see cref="Compute(Permanent)"/> instead re-entered the
    /// pass it is part of: the full pass reconciles every group grant
    /// (<see cref="SyncAbilityGrants"/>), the grant's scope asked each candidate
    /// for its full characteristics, and that nested pass reconciled the grant
    /// again. This pass applies only layers 1-4 and never reconciles grants, so
    /// it cannot recurse into a later layer.</para>
    ///
    /// <para>CR 613.6: a type-changing effect that applies in layer 4 keeps
    /// applying even if a later layer removes the ability that generated it, so
    /// no layer-6 ability-strip filter is applied here. Served from the full
    /// layered cache when it is fresh; otherwise memoized against the same
    /// generation counter.</para>
    /// </summary>
    public IReadOnlySet<Majik.Core.Cards.Types.CardType> EffectiveTypes(Permanent perm)
    {
        if (perm == null) throw new ArgumentNullException(nameof(perm));
        return TypeLine(perm).types;
    }

    // CR 613.1a–d. A membership query needs no layer working set when
    // neither a copy nor an early-layer effect can change the type line.
    internal bool ContainsType(Permanent permanent, CardType type) =>
        _cache.TryGetValue(permanent, out var full) && full.gen == _generation
            ? full.chars.Types.Contains(type)
            : HasUnchangedTypeLine(permanent) ? permanent.CardTypes.Contains(type) : TypeLine(permanent).types.Contains(type);

    internal bool ContainsSubtype(Permanent permanent, CardSubtype subtype)
    {
        if (_cache.TryGetValue(permanent, out var full) && full.gen == _generation)
            return full.chars.Subtypes.Contains(subtype);
        if (!HasUnchangedTypeLine(permanent)) return TypeLine(permanent).subtypes.Contains(subtype);
        // CR 205.3d. A printed creature subtype still requires a creature or kindred type.
        return permanent.Subtypes.Contains(subtype)
            && (!CreatureTypes.IsCreatureType(subtype) || permanent.CardTypes.CanHaveCreatureTypes());
    }

    private bool HasUnchangedTypeLine(Permanent permanent)
    {
        // A multi-face printed type line would materialize the selected faces.
        // Reuse the generation's layered line for repeated membership reads.
        if (permanent.PrintedDefinition?.Faces.Count > 1 || CopyEffectsOn(permanent).Count != 0) return false;
        if (_typeWriters.Generation != _generation)
        {
            GetNonSnapshotEffects(out var effects);
            EffectWalks++;
            _typeWriters = (_generation, effects.Exists(static effect => effect.Layer <= Layer.Type && effect.ChangesCharacteristics));
        }
        return !_typeWriters.Any;
    }

    // Whether any effect but the copies on one permanent can write a type line: one walk for each generation.
    private (long Generation, bool Any) _typeWriters = (-1, false);

    /// <summary>How often a short way read the whole list of effects.</summary>
    internal int EffectWalks { get; private set; }

    /// <summary>The type line after layers 1-4, by permanent, for the
    /// generation it was computed in.</summary>
    private Dictionary<Permanent, (long gen, IReadOnlySet<Majik.Core.Cards.Types.CardType> types, IReadOnlySet<Majik.Core.Cards.Types.CardSubtype> subtypes, IReadOnlySet<Majik.Core.Cards.Types.CardSupertype> supertypes)> _typesCache
        = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// CR 613.1a-d — the type line (card types, subtypes and supertypes) after the copy (1)
    /// and type-changing (4) layers, the one read behind
    /// <see cref="EffectiveTypes"/>, <see cref="EffectiveSubtypes"/> and a supertype read
    /// inside a pass: the full layered result when it is fresh, else the memoized layers
    /// 1-4 pass. A read made from inside that pass for the same permanent (a layer-4 effect
    /// asking about the object it is deciding on) answers with the printed type line.
    /// </summary>
    private (IReadOnlySet<Majik.Core.Cards.Types.CardType> types, IReadOnlySet<Majik.Core.Cards.Types.CardSubtype> subtypes, IReadOnlySet<Majik.Core.Cards.Types.CardSupertype> supertypes) TypeLine(Permanent perm)
    {
        var gen = _generation;
        if (_cache.TryGetValue(perm, out var full) && full.gen == gen)
            return (full.chars.Types, full.chars.Subtypes, full.chars.Supertypes);
        if (_typesCache.TryGetValue(perm, out var cached) && cached.gen == gen)
            return (cached.types, cached.subtypes, cached.supertypes);
        if (IndependentTokenSnapshot(perm, Layer.Type)?.Values is { } values)
        {
            _typesCache[perm] = (gen, values.Types, values.Subtypes, values.Supertypes);
            return (values.Types, values.Subtypes, values.Supertypes);
        }
        if (TypeLayerAt(perm) is { } typeLayer)
        {
            var row = typeLayer.View[perm.Ref];
            return (row.Types, row.Subtypes, row.Supertypes);
        }
        if (!EnterPass(perm, PassKind.Types))
        {
            var printed = SeedPrintedCharacteristics(perm);
            return (printed.Types, printed.Subtypes, printed.Supertypes);
        }
        try
        {
            var chars = SettleCreatureTypes(CharacteristicsThrough(perm, Layer.Type));
            _typesCache[perm] = (gen, chars.Types, chars.Subtypes, chars.Supertypes);
            return (chars.Types, chars.Subtypes, chars.Supertypes);
        }
        finally { ExitPass(perm, PassKind.Types); }
    }

    // Share one ordered pass per generation for effects carrying their type-layer recipients
    // forward or adding a creature subtype to a group that can change in layer 4 (CR 613.6, 613.8).
    private Majik.Core.Layers.Legacy.LiveTypeLayer? TypeLayerAt(Permanent permanent)
    {
        if (_readingTypeLayer || !permanent.IsPresentOnBattlefield
            || (_orderedTypeEffects == 0 || SoleSubtypeEffect) && !TypeEffectsMayDepend()
            || (permanent.Controller ?? permanent.Owner)?.Game is not { } game
            || !ReferenceEquals(game.Services.Effects, this)) return null;
        var generation = _generation;
        if (_typeLayer.Result is null || _typeLayer.Generation != generation)
        {
            // A read made while the pass is captured answers for its own object, as any re-entry does,
            // and that answer is not kept: it can be in timestamp order.
            Majik.Core.Layers.Legacy.LiveTypeLayer read;
            _readingTypeLayer = true;
            try
            {
                using var caches = IsolateReadCaches();
                read = Majik.Core.Layers.Legacy.LegacyBoard.ReadTypeLayer(game);
            }
            finally { _readingTypeLayer = false; }
            _typeLayer = (generation, read);
            TypePasses++;
        }
        return _typeLayer.Result.View.TryGet(permanent.Ref, out _) ? _typeLayer.Result : null;
    }

    // CR 613.8a: whether one type-layer effect may change what another reads, so that timestamp order
    // alone can be wrong. Worked out once per generation, from the data: no board is captured for it.
    // An effect in force that the pass cannot try truthfully (it has no data) leaves such a board
    // with the order it had.
    private bool TypeEffectsMayDepend()
    {
        if (_typeCollision.Generation == _generation) return _typeCollision.Result;
        var reads = Layers.CharacteristicSet.None;
        var writes = Layers.CharacteristicSet.None;
        var collides = false;
        foreach (var effect in _effects)
        {
            if (!effect.ChangesCharacteristics) continue;
            var data = effect as IDefinedEffect;
            var definition = data?.Def ?? effect.PaymentDefinition;
            if (definition is null)
            {
                if (effect.Layer != Layer.Type || !effect.IsActive()
                    || effect is StaticAbilityEffect { StaticSource.IsPhasedOut: true }) continue;
                collides = false;
                break;
            }
            var itsWrites = Layers.CharacteristicSet.None;
            var itsReads = Layers.CharacteristicSet.None;
            var typed = false;
            foreach (var part in definition.Parts)
            {
                if (part.Sublayer != Layers.Sublayer.Type) continue;
                typed = true;
                itsWrites |= part.Changes;
                itsReads |= part.Reads;
            }
            if (!typed) continue;
            // CR 611.2c: the set of an effect on one object is fixed; no other effect changes it.
            var locked = data is null ? effect is not StaticAbilityEffect : data.Anchor is not null && effect is DefinedEffect;
            if (!locked)
                itsReads |= definition.Affects is ViewSelector selected ? selected.Reads : Layers.CharacteristicSet.All;
            // A static ability's effect exists only while its object has the ability (CR 305.7, 613.8a).
            if (effect.StaticAbilityOf is not null) itsReads |= Layers.CharacteristicSet.Abilities;
            collides |= (itsReads & writes) != 0 || (itsWrites & reads) != 0;
            reads |= itsReads;
            writes |= itsWrites;
        }
        _typeCollision = (_generation, collides);
        return collides;
    }

    // CR 613.6, 613.8: with no competing effect the seed is the complete layer-4 input.
    // CharacteristicEffectsOn selects once and reuses that selection for the 7b continuation.
    private bool SoleSubtypeEffect => _effects is [DefinedStaticEffect { AddsCreatureSubtypes: true }];

    internal bool StartedOn(DefinedStaticEffect effect, Permanent permanent) =>
        SoleSubtypeEffect ? DefinedEffects.Picks(effect, this, permanent)
            : TypeLayerAt(permanent)?.Includes(effect, permanent.Ref) is true;

    private static bool Applies(ContinuousEffect effect, Permanent permanent, Majik.Core.Layers.Legacy.LiveTypeLayer? typeLayer) =>
        typeLayer is not null && effect.Layer == Layer.Type
            ? typeLayer.Includes(effect, permanent.Ref)
            : effect.IsLive() && effect.AppliesTo(permanent);

    private List<ContinuousEffect> CharacteristicEffectsOn(Permanent permanent,
        Majik.Core.Layers.Legacy.LiveTypeLayer? typeLayer, Layer through)
    {
        if (permanent.IsPhasedOut) return [];
        var applicable = new List<ContinuousEffect>();
        var indexed = GetNonSnapshotEffects(out var effects);
        foreach (var effect in effects) Consider(effect);
        if (indexed)
        {
            var copies = CopyEffectsOn(permanent);
            for (var i = 0; i < copies.Count; i++) Consider(copies[i]);
        }
        return applicable;

        void Consider(ContinuousEffect effect)
        {
            if (!effect.ChangesCharacteristics) return;
            if (effect.Layer > through && (through != Layer.Abilities || !effect.GrantsAbilitiesBeforeItsLayer)) return;
            if (!Applies(effect, permanent, typeLayer)) return;
            if (through >= Layer.Abilities && IsLost(effect)) return;
            applicable.Add(effect);
        }
    }

    private void ForgetOrderedTypes(ContinuousEffect effect)
    {
        if (effect is DefinedStaticEffect { NeedsOrderedTypes: true } && --_orderedTypeEffects == 0)
            _typeLayer = default;
    }

    private PermanentCharacteristics CharacteristicsThrough(Permanent perm, Layer last)
    {
        var chars = SeedPrintedCharacteristics(perm);
        if (_effects.Count == 0 || perm.IsPhasedOut) return chars;

        var layers = CharacteristicEffectsOn(perm, null, last);
        if (layers is [var single])
        {
            single.Apply(chars);
            return chars;
        }
        if (layers.Count == 0) return chars;
        foreach (var group in layers.GroupBy(e => (int)e.Layer).OrderBy(g => g.Key))
        {
            foreach (var effect in TopoSortByDependencies(group.ToList()))
            {
                effect.Apply(chars);
            }
        }
        return chars;
    }

    /// <summary>
    /// CR 613.1b — the controller of a permanent. A control-changing effect
    /// (<see cref="ControlEffects"/>) sets <see cref="Permanent.Controller"/>
    /// itself, so there is no second answer to compute here.
    /// </summary>
    public Player EffectiveController(Permanent perm)
    {
        if (perm == null) throw new ArgumentNullException(nameof(perm));
        return perm.Controller!;
    }
}

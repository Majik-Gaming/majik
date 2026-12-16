using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Players;

/// <summary>
/// CR 701.54 — "The Ring tempts you" subsystem. Models the per-player
/// emblem named <b>The Ring</b> together with the tempt counter and the
/// Ring-bearer designation. Reusable infrastructure shared by every
/// Lord-of-the-Rings card that tempts (Boromir, Frodo, Call of the Ring,
/// the One Ring promo, etc.) — a card tempts its controller via
/// <see cref="Player.TheRingTemptsYou(Cards.Permanent)"/>, which delegates
/// here.
///
/// ## What the Ring tracks (CR 701.54)
/// - <b>Tempt count</b> (<see cref="TemptCount"/>) — how many times this
///   player has been tempted. Drives which staged abilities are live.
/// - <b>Ring-bearer designation</b> (<see cref="RingBearer"/>, CR 701.54b/e)
///   — a non-copiable designation on one permanent the player controls.
///   "is your Ring-bearer" is true iff that permanent is on the
///   battlefield under this player's control with the designation
///   (<see cref="IsRingBearer(Cards.Permanent)"/>).
///
/// ## Staged abilities (CR 701.54c)
/// The emblem always has the always-on block restriction; the three
/// triggered abilities turn on as the tempt count crosses 2 / 3 / 4. Each
/// triggered ability is registered with the <see cref="TriggerManager"/>
/// once at Ring creation and guards on <see cref="TemptCount"/> at fire
/// time (CR 701.54c thresholds are "tempted 2/3/4 or more times"), so the
/// abilities self-activate as the player is tempted again without
/// re-registration.
///
/// - <b>(always)</b> "Your Ring-bearer is legendary and can't be blocked by
///   creatures with greater power." Modelled as a
///   <c>RuleEffects.BlockableOnlyBy</c> on the current Ring-bearer
///   (predicate: blocker power ≤ Ring-bearer power, CR 509.1b). The
///   effect follows the designation — it is moved when the bearer changes
///   (<see cref="DesignateRingBearer"/>). The layered grant of the legendary
///   supertype is visible to the legend rule (CR 704.5j).
/// - <b>(2+)</b> "Whenever your Ring-bearer attacks, draw a card, then
///   discard a card."
/// - <b>(3+)</b> "Whenever your Ring-bearer becomes blocked by a creature,
///   the blocking creature's controller sacrifices it at end of combat."
/// - <b>(4+)</b> "Whenever your Ring-bearer deals combat damage to a player,
///   each opponent loses 3 life."
/// </summary>
public sealed class RingState
{
    private readonly Player _owner;
    private readonly IEventBus? _eventBus;
    private readonly TriggerManager? _triggers;
    private readonly Func<IReadOnlyList<Player>>? _allPlayersResolver;

    private Permanent? _ringBearer;
    private ObjectRef _ringBearerObject;
    private DefinedEffect? _bearerBlockRestriction;
    private DefinedStaticEffect? _bearerLegendaryGrant;

    /// <summary>
    /// CR 701.54 — the Ring's owner is the tempted player; the emblem named
    /// The Ring lives in their command zone. The optional services let the
    /// staged triggered abilities drive themselves off the live event bus;
    /// when null the Ring is structural only (tempt counting + designation
    /// still work, abilities don't auto-fire).
    /// </summary>
    public RingState(
        Player owner,
        IEventBus? eventBus = null,
        TriggerManager? triggers = null,
        Func<IReadOnlyList<Player>>? allPlayersResolver = null)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _eventBus = eventBus;
        _triggers = triggers;
        _allPlayersResolver = allPlayersResolver;

        RegisterStagedTriggers();
    }

    /// <summary>CR 701.54 — how many times this player has been tempted.</summary>
    public int TemptCount { get; private set; }

    /// <summary>CR 701.54b — the permanent currently carrying the Ring-bearer
    /// designation, or null if the player has no Ring-bearer. Not a copiable
    /// value.</summary>
    public Permanent? RingBearer => _ringBearer is { } bearer && IsRingBearer(bearer) ? bearer : null;

    /// <summary>CR 701.54c — the always-on emblem clause makes the Ring-bearer
    /// legendary. True iff a Ring-bearer is designated. The actual supertype
    /// is now layer-mutated: <see cref="DesignateRingBearer"/> registers a
    /// <see cref="TypeEffects.GrantSupertype"/> (Layer 4) granting
    /// <see cref="CardSupertype.Legendary"/> to the bearer, so the legend-rule
    /// SBA observes it via the effective supertype set (CR 704.5k). This
    /// property remains as the convenience designation read.</summary>
    public bool RingBearerIsLegendary => RingBearer != null;

    /// <summary>CR 701.54e — true iff <paramref name="permanent"/> is on the
    /// battlefield under this player's control AND currently carries the
    /// Ring-bearer designation.</summary>
    public bool IsRingBearer(Permanent permanent)
    {
        if (permanent == null) return false;
        if (!ReferenceEquals(_ringBearer, permanent) || permanent.Ref != _ringBearerObject) return false;
        return permanent.Zone == ZoneType.Battlefield
               && ReferenceEquals(permanent.Controller, _owner);
    }

    /// <summary>
    /// CR 701.54a/d — perform one "the Ring tempts you" instruction.
    /// Increments the tempt count and (if a creature is offered) re-designates
    /// the Ring-bearer. Per CR 701.54a the player chooses a creature they
    /// control to become the Ring-bearer; <paramref name="chosenBearer"/> is
    /// that choice. Passing null leaves the existing Ring-bearer in place
    /// (legal when the player controls no creature — the tempt still counts,
    /// CR 701.54d).
    /// </summary>
    public void Tempt(Permanent? chosenBearer)
    {
        TemptCount++;
        if (chosenBearer != null)
        {
            DesignateRingBearer(chosenBearer);
        }
    }

    /// <summary>
    /// CR 701.54a/b — move the Ring-bearer designation onto
    /// <paramref name="bearer"/>. The designation is unique: assigning it to a
    /// new creature removes it from the previous one. The always-on
    /// block restriction (CR 509.1b) follows the designation.
    /// </summary>
    public void DesignateRingBearer(Permanent bearer)
    {
        ArgumentNullException.ThrowIfNull(bearer);

        ClearDesignation();
        _ringBearer = bearer;
        _ringBearerObject = bearer.Ref;

        // CR 701.54c — "Your Ring-bearer is legendary." Layer-4 supertype
        // grant on the new bearer (any permanent type). Routed through
        // TypeEffects.GrantSupertype so LegendRuleCheck's effective-supertype read
        // sees it (closes the v1 designation-property gap).
        // Invalidate cached characteristics when external game state changes (CR 613).
        bearer.ActiveEffects ??= _eventBus != null
            ? new ContinuousEffectsService(_eventBus)
            : new ContinuousEffectsService();
        _bearerLegendaryGrant = TypeEffects.GrantSupertype(
            bearer, CardSupertype.Legendary);
        bearer.ActiveEffects.Register(_bearerLegendaryGrant);

        // CR 701.54c — "can't be blocked by creatures with greater power".
        // A would-be blocker is legal iff its power ≤ the Ring-bearer's, both
        // as they are now (CR 613.4): the bearer is whatever creature was
        // chosen, a land animated into one included.
        _bearerBlockRestriction = RuleEffects.BlockableOnlyBy(
            source: bearer,
            blocker => !IsRingBearer(bearer)
                || blocker is Permanent c && c.GetEffectivePower() <= bearer.GetEffectivePower());
        bearer.ActiveEffects.Register(_bearerBlockRestriction);
    }

    internal void BearerChangedControl(Permanent permanent)
    {
        if (ReferenceEquals(_ringBearer, permanent) && !ReferenceEquals(permanent.Controller, _owner))
            ClearDesignation();
    }

    private void ClearDesignation()
    {
        var effects = _ringBearer?.ActiveEffects;
        if (_bearerBlockRestriction != null) effects?.Unregister(_bearerBlockRestriction);
        if (_bearerLegendaryGrant != null) effects?.Unregister(_bearerLegendaryGrant);
        _bearerBlockRestriction = null;
        _bearerLegendaryGrant = null;
        _ringBearer = null;
        _ringBearerObject = default;
    }

    // ------------------------------------------------------------------
    // Staged triggered abilities (CR 701.54c). Registered once; each guards
    // on the live TemptCount threshold at fire time.
    // ------------------------------------------------------------------

    private void RegisterStagedTriggers()
    {
        if (_triggers == null) return;

        RegisterAttackDrawDiscardTrigger();
        RegisterBlockedSacrificeTrigger();
        RegisterCombatDamageLifeLossTrigger();
    }

    /// <summary>CR 701.54c (2+) — "Whenever your Ring-bearer attacks, draw a
    /// card, then discard a card." (CR 508.1f). Guards on the live
    /// <see cref="TemptCount"/> threshold at fire time.</summary>
    private void RegisterAttackDrawDiscardTrigger()
    {
        var attackTrigger = new TriggeredAbility(
            source: _owner,
            controller: _owner,
            condition: new EventTriggerCondition<CreatureAttacksEvent>((e, _) =>
            {
                if (TemptCount < 2) return false;
                return IsRingBearer(e.Attacker);
            }),
            effects: new IEffect[]
            {
                new Effect("The Ring (2+): draw a card, then discard a card", async rc =>
                {
                    var you = rc.YouOf(_owner);
                    var drawn = Majik.Core.Primitives.Fx.DrawCards(you, 1);
                    if (drawn.Count == 0) return;
                    // CR 701.9a — the Ring-bearer's controller chooses the card.
                    await Majik.Core.Primitives.DiscardChoice.DiscardAsync(rc, you, 1).ConfigureAwait(false);
                }),
            },
            activeZones: new[] { ZoneType.Battlefield, ZoneType.Command });
        _triggers!.RegisterTriggeredAbility(attackTrigger);
    }

    /// <summary>CR 701.54c, 509.3d — each blocking creature gets its own firing and delayed sacrifice.</summary>
    private void RegisterBlockedSacrificeTrigger() =>
        _triggers!.RegisterTriggeredAbility(BlockedSacrifice(_owner,
            Triggers.BecomesBlockedByACreature(attacker => TemptCount >= 3 && IsRingBearer(attacker))));

    internal const string BlockedSacrificeKind = "RingBlockedSacrifice";

    internal static string? KindOf(ITriggeredAbility trigger) =>
        trigger is TriggeredAbility { Source: Player } ability
        && ability.Effects.FirstOrDefault() is SacrificeBlockerAtEndOfCombat
            ? BlockedSacrificeKind : null;

    internal static TriggeredAbility BlockedSacrifice(Player owner, ITriggerCondition condition) => new(
        source: owner,
        controller: owner,
        condition: condition,
        effects: [new SacrificeBlockerAtEndOfCombat(owner)],
        activeZones: [ZoneType.Command]);

    private sealed class SacrificeBlockerAtEndOfCombat(Player owner) : IEffect
    {
        public string Description => "The Ring — Sacrifice the blocking creature at end of combat";

        public ValueTask ExecuteAsync(ResolutionContext rc)
        {
            var you = rc.YouOf(owner);
            if (rc.TriggeringObject is { } blocker && you.Game?.Services.Triggers is { } triggers)
                EndOfCombat.Do("The Ring — Sacrifice the blocking creature", you, you, triggers, blocker, Sacrifice);
            return ValueTask.CompletedTask;
        }

        private static async ValueTask Sacrifice(ICard card, ResolutionContext rc)
        {
            if (card.Controller is { } controller)
                await Fx.SacrificeIfYouControlAsync(card, controller, rc).ConfigureAwait(false);
        }
    }

    /// <summary>CR 701.54c (4+) / CR 510 — "Whenever your Ring-bearer deals
    /// combat damage to a player, each opponent loses 3 life."</summary>
    private void RegisterCombatDamageLifeLossTrigger()
    {
        var combatDamageTrigger = new TriggeredAbility(
            source: _owner,
            controller: _owner,
            condition: new EventTriggerCondition<CombatDamageDealtEvent>((e, _) =>
            {
                if (TemptCount < 4) return false;
                return e.TargetPlayer != null && IsRingBearer(e.Source);
            }),
            effects: new IEffect[]
            {
                new Effect("The Ring (4+): each opponent loses 3 life", () =>
                {
                    var everyone = _allPlayersResolver?.Invoke()
                        ?? (IReadOnlyList<Player>)new[] { _owner };
                    using var change = Fx.ChangeTogether(_owner);
                    foreach (var p in everyone)
                    {
                        if (ReferenceEquals(p, _owner)) continue;
                        if (p.HasLost) continue;
                        Fx.LoseLife(p, 3);
                    }
                }),
            },
            activeZones: new[] { ZoneType.Battlefield, ZoneType.Command });
        _triggers!.RegisterTriggeredAbility(combatDamageTrigger);
    }
}

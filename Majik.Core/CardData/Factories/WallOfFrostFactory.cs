using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Wall of Frost (Ice Age / many reprints, {1}{U}{U}).
///
/// Creature — Wall, mana cost {1}{U}{U}, 0/7.
/// Oracle text:
///   "Defender.
///    Whenever this creature blocks a creature, that creature doesn't
///    untap during its controller's next untap step."
///
/// ## Implemented (v1)
/// - 0/7 Creature — Wall, mana cost {1}{U}{U}, owner/controller wired.
/// - <b>Defender keyword (CR 702.3)</b>: wired as a
///   <see cref="KeywordAbility"/> marker so
///   <see cref="Majik.Core.Combat.CombatAbilities.HasDefender"/> surfaces
///   it for block-legality (Wall of Frost cannot be declared as an
///   attacker). Mirrors <see cref="WallOfRootsFactory"/>.
/// - <b>"Whenever this creature blocks a creature" trigger (CR 603.1)</b>:
///   fires on <see cref="BlockersDeclaredEvent"/> when Wall of Frost
///   appears as a blocker in the declared set. The engine fires a single
///   <see cref="BlockersDeclaredEvent"/> carrying the whole combat; the
///   trigger condition filters to "this card is listed as a blocker".
///   This is the same binding pattern used by
///   <see cref="SmugglersCopterFactory"/>'s "attacks or blocks" trigger.
///   For each attacker that Wall of Frost is blocking, that creature
///   doesn't untap during its controller's next untap step
///   (<see cref="UntapStepRestrictions.SkipItsControllersNextUntapStep"/>,
///   CR 502.3, 611.2b), which the untap step itself ends.
///   - Wall of Frost does <b>not</b> tap the blocked creature (distinct
///     from Frost Lynx's ETB). CR 509.1 — the skip-untap is the sole
///     effect of this trigger.
///
/// ## Overloads
/// - <see cref="Create(Player)"/> — shape-only (no trigger wiring).
///   Suitable for identity tests and the <see cref="NamedCardFactory"/>
///   dispatcher.
/// - <see cref="Create(Player, TriggerManager?)"/> — attaches the trigger
///   to a <see cref="TriggerManager"/>.
/// </summary>
[CardName("Wall of Frost")]
public static class WallOfFrostFactory
{
    public const string CardName = "Wall of Frost";
    public const string PrintedManaCost = "{1}{U}{U}";
    public const int Power = 0;
    public const int Toughness = 7;

    /// <summary>
    /// Construct Wall of Frost with no bus/trigger wiring. Suitable for
    /// identity tests and the <see cref="NamedCardFactory"/> dispatcher.
    /// </summary>
    public static Creature Create(Player owner)
        => Create(owner, triggers: null);

    /// <summary>
    /// Construct a fully-wired Wall of Frost.
    ///
    /// When <paramref name="triggers"/> is supplied, the blocks trigger
    /// is registered for bus-driven firing.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="triggers">TriggerManager to register the blocks trigger
    /// against. May be null — trigger is structurally attached only.</param>
    public static Creature Create(
        Player owner,
        TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Wall });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.3 — Defender keyword marker. Wired so
        // CombatAbilities.HasDefender surfaces it for block-legality.
        // Mirrors WallOfRootsFactory.
        card.AddAbility(new KeywordAbility("Defender", card, owner));

        // --------------------------------------------------------------------
        // "Whenever this creature blocks a creature, that creature doesn't
        //  untap during its controller's next untap step." (CR 603.1)
        //
        // Engine hook: BlockersDeclaredEvent fires once per declare-blockers
        // step, carrying the full combat. The trigger condition fires when
        // this card appears in the combat's blocker list (same pattern as
        // SmugglersCopterFactory's blocks condition — CR 509.1g).
        //
        // The effect needs to know which attacker(s) Wall of Frost was
        // blocking. TriggeredAbility.Effects do not receive the triggering
        // event, so we capture the triggering combat in a closure array
        // (same technique as WallOfRootsFactory's usedThisTurn[] slot)
        // at condition-evaluation time and consume it at effect-resolution
        // time. The slot is per-Create-invocation, keyed by the card
        // instance, so concurrent cards each get their own independent
        // capture.
        // --------------------------------------------------------------------
        // The creatures it blocked, each as the object it was then: "that
        // creature" is fixed when the ability triggers (CR 603.3, 400.7), and
        // the Wall may be gone when it resolves.
        var blocked = new (Permanent Attacker, ObjectRef Object)[]?[] { null };

        var blocksTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: new EventTriggerCondition<BlockersDeclaredEvent>((e, _) =>
            {
                // CR 509.1g — fires when Wall of Frost is a declared blocker.
                var isBlocker = e.Combat.IsBlocking(abilitySource);
                if (isBlocker) blocked[0] = [.. e.Combat.AttackersBlockedBy(abilitySource).Select(a => (a, a.Ref))];
                return isBlocker;
            }),
            effects: new IEffect[]
            {
                Effect.WithContext(
                    $"{CardName}: blocked creature(s) skip their controller's next untap step",
                    rc =>
                    {
                        var attackers = blocked[0];
                        blocked[0] = null; // consume
                        ResolveBlocksTrigger(attackers);
                    }),
            },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(blocksTrigger);
        triggers?.RegisterTriggeredAbility(blocksTrigger);

        return card;
    }

    // --- Block-trigger body (CR 502.3 / 611.2b) ----------------------------

    private static void ResolveBlocksTrigger(IReadOnlyList<(Permanent Attacker, ObjectRef Object)>? attackers)
    {
        if (attackers == null) return;

        // "That creature doesn't untap during its controller's next untap step."
        foreach (var (attacked, named) in attackers)
        {
            if (attacked.Zone != ZoneType.Battlefield || attacked.Ref != named) continue;
            UntapStepRestrictions.SkipItsControllersNextUntapStep(attacked);
        }
    }
}

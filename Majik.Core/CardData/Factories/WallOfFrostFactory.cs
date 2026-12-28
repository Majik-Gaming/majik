using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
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
/// - <b>"Whenever this creature blocks a creature" trigger (CR 509.3b)</b>:
///   <see cref="Triggers.BlocksACreatureSelf"/>, once for each attacker it is
///   declared blocking. That creature doesn't untap during its controller's
///   next untap step
///   (<see cref="UntapStepRestrictions.SkipItsControllersNextUntapStep"/>,
///   CR 502.3, 611.2b), which the untap step itself ends.
///   - Wall of Frost does <b>not</b> tap the blocked creature (distinct
///     from Frost Lynx's ETB): the skip-untap is the sole effect.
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

        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.3 — Defender keyword marker. Wired so
        // CombatAbilities.HasDefender surfaces it for block-legality.
        // Mirrors WallOfRootsFactory.
        card.AddAbility(new KeywordAbility("Defender", card, owner));

        // CR 509.3b — "Whenever this creature blocks a creature, that creature
        // doesn't untap during its controller's next untap step." One firing
        // for each creature, naming it (CR 113.7a): the Wall may be gone, and
        // that creature a new object (CR 400.7), when it resolves.
        var blocksTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.BlocksACreatureSelf(),
            effects: new IEffect[]
            {
                Effect.WithContext(
                    $"{CardName}: blocked creature skips its controller's next untap step",
                    rc =>
                    {
                        if (rc.TriggeringObject is { } named
                            && TrackedObject.Of(named).Current is Permanent { IsPresentOnBattlefield: true } blocked)
                            UntapStepRestrictions.SkipItsControllersNextUntapStep(blocked);
                    }),
            },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(blocksTrigger);
        triggers?.RegisterTriggeredAbility(blocksTrigger);

        return card;
    }
}

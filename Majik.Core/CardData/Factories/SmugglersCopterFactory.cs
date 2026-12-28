using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Smuggler's Copter (Kaladesh, {2}).
///
/// Legendary Artifact — Vehicle 3/3. Oracle text:
///   "Flying"
///   "Whenever Smuggler's Copter attacks or blocks, you may draw a card.
///    If you do, discard a card."
///   "Crew 1"
///
/// ## Implementation
///
/// - An artifact — Vehicle, not a creature until crewed (CR 301.7); its
///   printed 3/3 applies while it is one. Not legendary.
/// - <b>Flying</b> (CR 702.9): <see cref="KeywordAbility"/> marker consumed
///   by <see cref="CombatAbilities.HasFlying"/>.
/// - <b>Attack-or-block loot trigger</b> (CR 508.3a, 509.3a):
///   one <see cref="TriggeredAbility"/> on
///   <see cref="Triggers.AttacksOrBlocksSelf"/>. The effect is the canonical "loot 1" —
///   <see cref="Majik.Core.Primitives.Fx.DrawCardsAsync"/> 1 then
///   <see cref="Majik.Core.Primitives.DiscardChoice"/> 1 under the controller.
/// - <b>Crew 1</b> (CR 702.122): <see cref="CrewCost"/>, paid through the
///   activated ability <see cref="Majik.Core.Keywords.CrewAndSaddle"/> adds
///   from the printed keyword line (<c>KeywordBinder</c>).
///
/// ## Choices (CR 701.9a)
/// - <b>"You may" prompt</b>: the trigger asks whether to draw (CR 603.5); if
///   they do, they choose the card to discard through
///   <see cref="Majik.Core.Primitives.DiscardChoice"/>.
/// </summary>
[CardName("Smuggler's Copter")]
public static class SmugglersCopterFactory
{
    public const string CardName = "Smuggler's Copter";
    public const string PrintedManaCost = "{2}";
    public const int CrewCost = 1;
    public const int VehiclePower = 3;
    public const int VehicleToughness = 3;

    /// <summary>
    /// Construct Smuggler's Copter with no live wiring. The loot trigger
    /// is attached to the card shape; not registered with a trigger
    /// manager. Suitable for dispatcher / structural tests.
    /// </summary>
    public static Artifact Create(Player owner) =>
        Create(owner, triggers: null);

    /// <summary>
    /// Construct Smuggler's Copter with optional runtime services. When
    /// <paramref name="triggers"/> is supplied, the loot trigger is
    /// registered so bus-driven attack / block events place it on the
    /// stack automatically.
    /// </summary>
    public static Artifact Create(
        Player owner,
        TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // CR 301.7 — a Vehicle is an artifact, not a creature. Its printed power
        // and toughness apply while something makes it one (crew, CR 702.122a).
        var card = new Artifact(
            name: CardName,
            manaCost: PrintedManaCost,
            subtypes: new[] { CardSubtype.Vehicle });
        Permanent abilitySource = card;
        card.SetPrintedPowerToughness(VehiclePower, VehicleToughness);

        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // Flying — CR 702.9. KeywordAbility marker; combat code reads it
        // via CombatAbilities.HasFlying.
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        // CR 508.3a, 509.3a — "Whenever this Vehicle attacks or blocks, you
        // may draw a card. If you do, discard a card." One ability.
        var lootEffect = new Effect(
            $"{CardName}: draw a card, then discard a card",
            async rc =>
            {
                var controller = rc.You(abilitySource);
                // "You may draw a card" is asked by the trigger itself as it
                // resolves (CR 603.5, OptionalTriggerBinder). "If you do":
                // discard only when a card was drawn, and the controller
                // chooses it (CR 701.9a).
                var drawn = await Majik.Core.Primitives.Fx.DrawCardsAsync(controller, 1, rc).ConfigureAwait(false);
                if (drawn.Count == 0) return;
                await Majik.Core.Primitives.DiscardChoice.DiscardAsync(rc, controller, 1).ConfigureAwait(false);
            });

        var lootTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.AttacksOrBlocksSelf(),
            effects: new IEffect[] { lootEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(lootTrigger);
        triggers?.RegisterTriggeredAbility(lootTrigger);

        return card;
    }
}

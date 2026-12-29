using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Crackling Drake (Guilds of Ravnica, {U}{U}{R}{R}).
///
/// Creature — Drake, */4. Oracle text:
///   "Flying
///    Crackling Drake's power is equal to the total number of instant and
///    sorcery cards you own in exile and in your graveyard.
///    When this creature enters, draw a card."
///
/// ## Implementation
///
/// Three independent pieces, all expressible with existing engine primitives —
/// no new infrastructure:
///
/// 1. <b>Flying (CR 702.9)</b> — a <see cref="KeywordAbility"/> marker, read by
///    the combat block-restriction path (same shape as
///    <see cref="AzureDrakeFactory"/>).
///
/// CR 604.3 — the characteristic-defining ability is the card's own
/// (<see cref="CharacteristicPowerToughness"/>), declared in <c>Create</c>: it
/// works in every zone, and on the battlefield applies in layer 7a
/// (CR 613.4a).
///
/// Both zones use the shared count. An exiled card contributes only when
/// it has the required characteristics (CR 406.3a).
///
/// 3. <b>ETB draw (CR 603.6a)</b> — "When this creature enters, draw a card."
///    A <see cref="TriggeredAbility"/> firing on entering the battlefield that
///    draws one card for the controller; on an empty library it stamps the
///    CR 704.5b loss flag (same shape as <see cref="WallOfOmensFactory"/>).
/// </summary>
[CardName("Crackling Drake")]
public static class CracklingDrakeFactory
{
    public const string CardName = "Crackling Drake";
    public const string PrintedManaCost = "{U}{U}{R}{R}";

    /// <summary>Printed toughness — fixed, not characteristic-defining.</summary>
    public const int PrintedToughness = 4;

    private static readonly CharacteristicPowerToughness DefinedSize = CountedSize();

    private static CharacteristicPowerToughness CountedSize()
    {
        var kind = ObjectFilter.OwnedByYou & (ObjectFilter.Is(CardType.Instant) | ObjectFilter.Is(CardType.Sorcery));
        var power = Quantity.Count(Selector.CardsIn(ZoneType.Exile, kind))
            + Quantity.Count(Selector.CardsIn(ZoneType.Graveyard, kind));
        return new CountedPowerToughnessDef(power, Toughness: null).Bind();
    }

    /// <summary>Build the card, with its characteristic-defining ability.</summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Printed P/T = */4. Seed BasePower=0 (Layer 7a overwrites it on every
        // Compute); BaseToughness=4 is the real printed toughness.
        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: 0,
            toughness: PrintedToughness,
            subtypes: new[] { CardSubtype.Drake });

        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.9 — Flying marker. Block restrictions enforced by
        // CombatRules / CombatAbilities.
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        // ---------------------------------------------------------------
        // ETB triggered ability — CR 603.6a.
        //   "When this creature enters, draw a card."
        // ---------------------------------------------------------------
        var etbEffect = Fx.ControllerDraws(card, 1, $"{CardName} — controller draws a card on ETB");

        var etbTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnEnterBattlefieldSelf(card),
            effects: new IEffect[] { etbEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(etbTrigger);

        // CR 604.3 — characteristic-defining ability: the card's own, in every zone.
        card.DefinePowerToughness(DefinedSize);

        return card;
    }
}

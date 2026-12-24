using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Mogg War Marshal (Coldsnap / Modern Horizons 2,
/// Creature — Goblin Warrior {1}{R}).
///
/// Oracle text (Scryfall, verified):
///   "Echo {1}{R} (At the beginning of your upkeep, if this came under
///    your control since the beginning of your last upkeep, sacrifice it
///    unless you pay its echo cost.)
///    When Mogg War Marshal enters or dies, create a 1/1 red Goblin
///    creature token."
///
/// Echo (CR 702.30) is a marker and the live upkeep trigger; the "enters or dies" line is one ability (CR 603.2, 603.6a,
/// 603.6c, 700.4) whose token is created by the awaited operation (CR 614.12).
/// </summary>
[CardName("Mogg War Marshal")]
public static class MoggWarMarshalFactory
{
    public const string CardName = "Mogg War Marshal";
    public const string PrintedManaCost = "{1}{R}";
    public const int Power = 1;
    public const int Toughness = 1;
    public const string EchoCost = "{1}{R}";

    // CR 111.4: the line gives the token no name, so it is its subtype and "Token".
    private static readonly TokenFactory.TokenSpec GoblinToken = new(
        "Goblin Token", 1, 1, Subtypes: [CardSubtype.Goblin], Colors: [ManaColor.Red]);

    public static Creature Create(Player owner) => Create(owner, triggers: null);

    /// <summary>Its triggers are registered with <paramref name="triggers"/> when one is given (CR 603.2).</summary>
    public static Creature Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Goblin, CardSubtype.Warrior });

        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.49 — Echo {1}{R}. Description-only marker kept for keyword
        // observability (parameterised-keyword surface).
        card.AddAbility(new KeywordAbility(
            keyword: "Echo",
            source: card,
            controller: owner));

        // CR 702.49a — the live Echo triggered ability: "At the beginning of
        // your upkeep, if this came under your control since the beginning of
        // your last upkeep, sacrifice it unless you pay {1}{R}." Built via the
        // shared Echo primitive (one-shot upkeep pay-or-sacrifice). Registers
        // with the TriggerManager when supplied so it actually fires.
        var echoTrigger = Majik.Core.Keywords.EchoFactory.Build(
            card, Majik.Core.ValueObjects.ManaCost.Parse(EchoCost));
        card.AddAbility(echoTrigger);
        triggers?.RegisterTriggeredAbility(echoTrigger);

        // CR 603.2, 603.6a, 603.6c — "enters or dies": one ability that triggers on either event. The death looks back to the
        // battlefield (CR 603.10a).
        var tokenTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: new EitherSelfEvent(SelfEvent.Enters, SelfEvent.Dies),
            effects:
            [
                // CR 109.5, 603.3a, 603.10a — "you" is the controller of the ability as it resolves: after a death, the
                // controller the card had as it died, not its owner.
                new Effect(
                    $"{CardName}: create a 1/1 red Goblin creature token",
                    static rc => TokenFactory.CreateOnBattlefieldAsync(GoblinToken, rc.Controller, rc)),
            ],
            activeZones: [ZoneType.Battlefield]);

        card.AddAbility(tokenTrigger);
        triggers?.RegisterTriggeredAbility(tokenTrigger);

        return card;
    }
}

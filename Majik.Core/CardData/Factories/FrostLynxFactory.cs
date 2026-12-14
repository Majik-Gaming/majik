using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Frost Lynx (Magic Origins / reprints, {2}{U}).
///
/// Creature — Elemental Cat 2/2. Oracle text:
///   "When this creature enters, tap target creature an opponent controls.
///    That creature doesn't untap during its controller's next untap step."
///
/// ## Implemented (v1)
/// - 2/2 Creature — Elemental Cat, mana cost {2}{U}, owner/controller wired.
/// - <b>ETB triggered ability (CR 603.6a)</b> fired by
///   <see cref="CardMovedEvent"/> into <see cref="ZoneType.Battlefield"/>.
///   - TargetRequest declares 1..1 "target creature an opponent controls"
///     (mandatory — no printed "may"). target filter enumerates creature
///     permanents controlled by all opponents for the bot's ranker.
///   - On resolution (CR 608.2b): if the target is still on the battlefield,
///     it is tapped (CR 701.21a) and doesn't untap during its controller's
///     next untap step
///     (<see cref="UntapStepRestrictions.SkipItsControllersNextUntapStep"/>,
///     CR 502.3, 611.2b), which the untap step itself ends.
///
/// ## Overloads
/// - <see cref="Create(Player)"/> — card shape + ETB trigger. For shape tests
///   and the <see cref="NamedCardFactory"/> dispatcher.
/// - <see cref="Create(Player, TriggerManager?)"/> — full wiring:
///   TriggerManager registers the ETB trigger for production game setup.
/// </summary>
[CardName("Frost Lynx")]
public static class FrostLynxFactory
{
    public const string CardName = "Frost Lynx";
    public const string PrintedManaCost = "{2}{U}";
    public const int Power = 2;
    public const int Toughness = 2;

    /// <summary>
    /// Construct Frost Lynx with the ETB trigger attached for shape
    /// inspection. For shape tests and the <see cref="NamedCardFactory"/>
    /// dispatcher.
    /// </summary>
    public static Creature Create(Player owner)
        => Create(owner, triggers: null);

    /// <summary>
    /// Construct a fully-wired Frost Lynx: in a game the ETB trigger is
    /// registered with <paramref name="triggers"/> for automatic firing on
    /// <see cref="CardMovedEvent"/> to the battlefield.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="triggers">TriggerManager to register the ETB trigger
    /// against. May be null — trigger is attached to the card shape only.</param>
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
            subtypes: new[] { CardSubtype.Elemental, CardSubtype.Cat });

        card.SetOwner(owner);
        card.SetController(owner);

        // --------------------------------------------------------------------
        // ETB triggered ability (CR 603.6a).
        // "When this creature enters, tap target creature an opponent controls.
        //  That creature doesn't untap during its controller's next untap step."
        // --------------------------------------------------------------------
        TriggeredAbility? etbTrigger = null;

        var etbCondition = Triggers.OnEnterBattlefieldSelf(card);

        var etbEffect = Effect.WithContext(
            "Frost Lynx — tap target opponent creature; it skips its controller's next untap step",
            rc => ResolveEtbTrigger(etbTrigger));

        etbTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: etbCondition,
            effects: new[] { etbEffect },
            interveningIf: null,
            activeZones: new[] { ZoneType.Battlefield },
            targetRequests: new[]
            {
                TargetRequest.For(
                    TargetSpec.Target("target creature an opponent controls"),
                    BotIntent.Removal,
                    bringsItsPool: true),
            });

        card.AddAbility(etbTrigger);

        triggers?.RegisterTriggeredAbility(etbTrigger);

        return card;
    }

    // --- ETB body (CR 608.2b / 701.21a / 502.3 / 611.2b) ------------------

    private static void ResolveEtbTrigger(TriggeredAbility? etbTrigger)
    {
        if (etbTrigger == null) return;

        var chosen = etbTrigger.ChosenTargets;
        if (chosen.Count == 0 || chosen[0].Count == 0) return;
        if (chosen[0][0] is not Permanent target) return;

        // CR 608.2b — illegal target at resolution = no effect.
        if (target.Zone != ZoneType.Battlefield) return;

        // "Tap target creature ... That creature doesn't untap during its
        // controller's next untap step."
        UntapStepRestrictions.TapAndSkipNextUntapStep(target, etbTrigger.Controller);
    }
}

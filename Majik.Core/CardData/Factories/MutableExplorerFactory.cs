using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Mutable Explorer (Universes Beyond / FINAL FANTASY,
/// {2}{G}). Creature — Shapeshifter, 1/1.
///
/// Oracle text:
///   "Changeling (This card is every creature type.)
///    When this creature enters, create a tapped Mutavault token.
///    (It's a land with '{T}: Add {C}' and '{1}: This token becomes a 2/2
///     creature with all creature types until end of turn. It's still a land.')"
///
/// ## Implementation
///
/// - 1/1 Shapeshifter with mana cost {2}{G}. Colour identity green
///   (derived from the {G} pip per CR 202.2c).
/// - <b>Changeling (CR 702.73a, 604.3)</b> — every creature type in every zone
///   (<see cref="Changeling"/>), with the "Changeling" keyword marker.
/// - <b>ETB triggered ability (CR 603.1 / 603.6a)</b>: "When this
///   creature enters, create a tapped Mutavault token." Unconditional
///   self-ETB via <see cref="Triggers.OnEnterBattlefieldSelf"/>. Resolution
///   calls <c>MutavaultFactory.CreateAsToken</c> with
///   <c>tapped: true</c>, threading the same continuous-effects service
///   and zone service the parent was given so the token's animate ability
///   wires identically to a printed Mutavault. Controller closure
///   re-resolves at execute time so blink / control-change scenarios
///   create the token under the correct player.
///
/// ## Wiring overloads
/// - <see cref="Create(Player)"/> — shape only. ETB trigger is attached
///   to the card for shape inspection but not registered with any
///   <see cref="TriggerManager"/>. Suitable for dispatcher / structural
///   tests.
/// - <see cref="Create(Player, ContinuousEffectsService?, ZoneService?, TriggerManager?)"/>
///   — fully wired. The ETB trigger is registered with
///   <paramref name="triggers"/> so CardMovedEvent on the bus routes it
///   to the stack; the resulting Mutavault token's animate ability is
///   registered against the supplied continuous-effects service when its
///   {1} ability resolves.
///
/// ## Design notes
/// Changeling + the printed Mutavault-token oracle is the same pair
/// pattern as Chameleon Colossus / Mirror Entity (Changeling + body) plus
/// a token-creation rider, structurally closest to the "create a
/// Treasure token" ETB family (Goldspan Dragon, Smothering Tithe) — the
/// difference is the token is a Land, so the token construction routes
/// through <c>MutavaultFactory.CreateAsToken</c> instead of
/// <see cref="Majik.Core.Tokens.TokenFactory.CreateOnBattlefield"/>.
/// </summary>
[CardName("Mutable Explorer")]
public static class MutableExplorerFactory
{
    public const string CardName = "Mutable Explorer";
    public const string PrintedManaCost = "{2}{G}";
    public const int Power = 1;
    public const int Toughness = 1;

    /// <summary>
    /// Construct Mutable Explorer with no live wiring. ETB trigger is
    /// attached but not registered with any
    /// <see cref="TriggerManager"/>; token creation in the ETB closure
    /// still resolves but without the continuous-effects / zone services
    /// the resulting Mutavault token's animate ability won't register
    /// continuous effects. Suitable for dispatcher / structural tests.
    /// </summary>
    public static Creature Create(Player owner) =>
        Create(owner, effects: null, zones: null, triggers: null);

    /// <summary>
    /// Construct Mutable Explorer with optional runtime services. When
    /// <paramref name="triggers"/> is supplied, the ETB trigger is
    /// registered so CardMovedEvent on the bus routes it to the stack
    /// (the standard ETB wiring). The continuous-effects and zone
    /// services thread into the ETB closure so the spawned Mutavault
    /// token's animate ability registers correctly when activated.
    /// </summary>
    public static Creature Create(
        Player owner,
        ContinuousEffectsService? effects,
        ZoneService? zones,
        TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: [CardSubtype.Shapeshifter]);
        // CR 702.73a — changeling: every creature type, in every zone.
        Changeling.Define(card);
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // Changeling keyword marker (CR 702.73). Observational — the
        // subtype stamping above is what drives tribal-lord interactions;
        // this marker is for UI / future Changeling-aware enumerations
        // (e.g. "this creature has Changeling" predicates).
        card.AddAbility(new KeywordAbility("Changeling", card, owner));

        // ----------------------------------------------------------------
        // ETB triggered ability (CR 603.1 / 603.6a).
        //   "When this creature enters, create a tapped Mutavault token."
        // Unconditional self-ETB — no intervening-if (CR 603.4 does not
        // apply). The token is built from Mutavault's definition.
        // ----------------------------------------------------------------
        var etbCondition = Triggers.OnEnterBattlefieldSelf(card);

        var etbEffect = new Effect(
            $"{CardName}: create a tapped Mutavault token (when this creature enters)",
            async rc =>
            {
                var controller = rc.You(abilitySource);
                var token = Defined.Generated.Mutavault.Create(controller);
                token.MarkAsToken();
                // CR 111.1-2, 110.5b, 614.12: a new object, put onto the battlefield tapped by the zone service (#3933).
                var service = ResolvingGame.Zones(rc, zones) ?? ZoneServiceRegistry.Get(controller)
                    ?? Game.GameBuilder.BuildDetached().Services.Zones;
                await service.PutNewObjectOntoBattlefieldAsync(token, controller, rc, ZoneType.None,
                    entersTapped: true, auraEntry: null, onEntered: static _ => { }).ConfigureAwait(false);
            });

        var etbTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: etbCondition,
            effects: new IEffect[] { etbEffect },
            interveningIf: null,
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(etbTrigger);
        triggers?.RegisterTriggeredAbility(etbTrigger);

        return card;
    }
}

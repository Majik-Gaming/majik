using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Pinnacle Monk (Tarkir: Dragonstorm, {3}{R}{R}).
///
/// Creature — Djinn Monk 2/2. Oracle text:
///   "Prowess (Whenever you cast a noncreature spell, this creature gets
///    +1/+1 until end of turn.)
///    When this creature enters, return target instant or sorcery card from
///    your graveyard to your hand."
///
/// ## Implementation
///
/// - 2/2 Djinn Monk with mana cost {3}{R}{R}, mana value 5.
/// - <b>Prowess (CR 702.108)</b>: the keyword and its trigger
///   (<see cref="ProwessFactory.Build"/>), pumping on the game's
///   continuous-effects service.
/// - <b>ETB triggered ability (CR 603.1 / CR 603.6a)</b>:
///   "When this creature enters, return target instant or sorcery card from
///    your graveyard to your hand." Fires on self-ETB. Declares a 1..1
///   <see cref="TargetRequest"/> for an instant or sorcery card in the
///   controller's graveyard; on resolution, moves the chosen card to the
///   controller's hand via <see cref="Fx.ReturnFromGraveyardToHand"/>.
///   CR 608.2b — if the target is no longer a legal instant/sorcery in the
///   graveyard at resolution, the effect does nothing.
///
/// ## Rules citations
/// - CR 702.108 — Prowess.
/// - CR 603.1 / CR 603.6a — Triggered ability; battlefield-active.
/// - CR 608.2b — Illegal target on resolution.
/// - CR 701.11 — Return to hand.
/// </summary>
[CardName("Pinnacle Monk")]
public static class PinnacleMonkFactory
{
    public const string CardName = "Pinnacle Monk";
    public const string PrintedManaCost = "{3}{R}{R}";
    public const int Power = 2;
    public const int Toughness = 2;

    /// <summary>The deck-build entry point. The TriggerManager binds the
    /// card's triggered abilities by zone (CR 603.6).</summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var card = Create(ctx.Owner);
        // CR 702.108a — the prowess trigger pumps on the game's layers service.
        card.AddAbility(ProwessFactory.Build(card, ctx.Services.Effects));
        return card;
    }

    /// <summary>The card with no game: the keyword and the enters trigger. The
    /// prowess trigger needs a game's layers service.</summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Djinn, CardSubtype.Monk });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new KeywordAbility("Prowess", card, owner));

        // ----------------------------------------------------------------
        // ETB triggered ability (CR 603.1 / CR 603.6a).
        //   "When this creature enters, return target instant or sorcery
        //    card from your graveyard to your hand."
        // Self-ETB via EventTriggerCondition<CardMovedEvent> (same condition
        // shape as SnapcasterMageFactory). Declares a 1..1 TargetRequest;
        // at resolution, CR 608.2b applied: the target must still be an
        // instant or sorcery in the controller's graveyard.
        // ----------------------------------------------------------------
        TriggeredAbility? etb = null;
        var etbCondition = Triggers.AfterZoneChange(
            (e, _) => ReferenceEquals(e.Card, abilitySource) && e.ToZone == ZoneType.Battlefield);

        var etbEffect = Effect.WithContext(
            $"{CardName}: return target instant or sorcery card from your graveyard to your hand (ETB)",
            rc =>
            {
                if (etb == null) return;
                var chosen = etb.ChosenTargets;
                if (chosen.Count == 0 || chosen[0].Count == 0) return;

                var raw = chosen[0][0];
                if (raw is not Card target) return;

                // CR 608.2b — illegal-on-resolution check. The target must
                // still be (a) in the controller's graveyard and (b) an
                // instant or sorcery card.
                if (target.Zone != ZoneType.Graveyard) return;
                var controller = rc.You(abilitySource);
                if (!ReferenceEquals(target.Owner, controller)) return;
                if (!CurrentCharacteristics.HasType(target, CardType.Instant) && !CurrentCharacteristics.HasType(target, CardType.Sorcery)) return;

                // CR 701.11 — return to hand.
                Fx.ReturnFromGraveyardToHand(target);
            });

        etb = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: etbCondition,
            effects: new[] { etbEffect },
            interveningIf: null,
            activeZones: new[] { ZoneType.Battlefield },
            targetRequests: new[]
            {
                TargetRequest.For(TargetSpec.Target("target instant or sorcery card in your graveyard")),
            });

        card.AddAbility(etb);

        return card;
    }
}

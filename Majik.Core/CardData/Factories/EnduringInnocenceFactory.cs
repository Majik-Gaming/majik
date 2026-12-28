using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Enduring Innocence (Duskmourn, {1}{W}{W}).
/// Enchantment Creature — Sheep Glimmer 2/1. Oracle text (verified against
/// Scryfall):
///   "Lifelink
///    Whenever one or more other creatures you control with power 2 or less
///    enter, draw a card. This ability triggers only once each turn.
///    When Enduring Innocence dies, if it was a creature, return it to the
///    battlefield under its owner's control. It's an enchantment. (It's not a
///    creature.)"
///
/// Member of the "Enduring" Glimmer cycle (Duskmourn). The base shape (name,
/// Creature + Enchantment types, Sheep + Glimmer subtypes, {1}{W}{W}, 2/1) is
/// materialised from the embedded JSON definition (<c>enduring-innocence.json</c>)
/// via <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The JSON declares no abilities —
/// the Lifelink marker, the once-per-turn small-creature ETB draw trigger, and
/// the dies → return-as-enchantment trigger are layered on here (same
/// JSON-backed-identity + code-attached-behaviour posture as
/// <see cref="EnduringCuriosityFactory"/>).
///
/// ## Implemented (v1)
///
/// - <b>Lifelink (CR 702.15)</b>: a <see cref="KeywordAbility"/> marker (same
///   marker-keyword posture used for other parsed keywords on JSON-backed
///   creatures, e.g. Flash on <see cref="EnduringCuriosityFactory"/>). The
///   damage-dealt life-gain path reads this marker.
///
/// - <b>"Whenever one or more OTHER creatures you control with power 2 or less
///   enter, draw a card. This ability triggers only once each turn."
///   (CR 603.1 / CR 603.6a / CR 603.2c)</b>: a <see cref="TriggeredAbility"/>
///   over <see cref="CardMovedEvent"/> whose predicate matches when the
///   entering card (a) lands on the battlefield, (b) is a Creature, (c) is
///   controlled by THIS card's controller, (d) is NOT this card itself
///   (CR 109.5 — "other"), and (e) has <see cref="Creature.BasePower"/> ≤ 2
///   (printed P/T read; CR 208.2 — same posture as
///   <see cref="GuideOfSoulsFactory"/> / <see cref="MentorOfTheMeekFactory"/>).
///   The "triggers only once each turn" clause is
///   <see cref="TriggeredAbility.OnceEachTurnLine"/>. On resolution the
///   controller draws one card (<see cref="Fx.DrawCardsAsync"/>; empty library flags
///   the player for the state-based loss per CR 704.5b).
///
/// - <b>Dies → return as an enchantment (CR 603.4, 603.10a, 205.1a, 613.1d)</b>:
///   a <see cref="TriggeredAbility"/> over <see cref="Triggers.OnDiesAsACreature"/>,
///   which reads the type the card had immediately before it left (CR 603.10a). On resolution the card
///   returns under its owner's control and <see cref="TypeEffects.NotACreature"/>
///   is registered on the object it returned as: it ends when that object leaves
///   (CR 400.7), and a death as an enchantment returns nothing.
///
/// ## Deferred (v1 gaps)
///
/// - <b>Real Lifelink life-gain</b> is supplied by the damage path reading the
///   Lifelink marker; the factory only attaches the marker (same posture as
///   the other keyword markers on JSON-backed creatures).
/// - <b>Effective vs printed power</b>: reads <see cref="Creature.BasePower"/>
///   (printed P/T) — same posture as Guide of Souls / Mentor of the Meek.
/// </summary>
[CardName("Enduring Innocence")]
public static class EnduringInnocenceFactory
{
    public const string CardName = "Enduring Innocence";
    public const string Slug = "enduring-innocence";

    /// <summary>Maximum (printed) power of an entering creature that triggers the draw.</summary>
    public const int MaxTriggeringPower = 2;

    /// <summary>Cards drawn per once-per-turn small-creature-ETB trigger.</summary>
    public const int DrawCount = 1;

    /// <summary>
    /// Construct Enduring Innocence with no live runtime services. The Lifelink
    /// marker + both triggers are attached for shape inspection. This is the
    /// overload <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Creature Create(Player owner) =>
        Create(owner, triggers: null, continuousEffects: null, zoneService: null);

    /// <summary>
    /// Construct Enduring Innocence with optional runtime services.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="triggers">When supplied, both triggered abilities are
    /// registered so the matching events land them on the stack automatically.</param>
    /// <param name="continuousEffects">The layers service the returned card's
    /// "It's an enchantment" effect is registered on when no resolving game gives
    /// one.</param>
    /// <param name="zoneService">When supplied, the dies trigger's graveyard →
    /// battlefield return routes through <see cref="ZoneService.MoveCard"/> so
    /// ETB triggers fire (CR 603.6a); raw-zone fallback otherwise.</param>
    public static Creature Create(
        Player owner,
        TriggerManager? triggers,
        ContinuousEffectsService? continuousEffects,
        ZoneService? zoneService)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Creature +
        // Enchantment types, Sheep + Glimmer subtypes, {1}{W}{W}, 2/1). The JSON
        // carries no abilities — Lifelink + the two triggers are layered on below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);
        Permanent abilitySource = card;

        // CR 702.15 — Lifelink. Marker keyword read by the damage path.
        card.AddAbility(new KeywordAbility("Lifelink", card, owner));

        // ----------------------------------------------------------------
        // "Whenever one or more OTHER creatures you control with power 2 or
        //  less enter, draw a card. This ability triggers only once each turn."
        //  (CR 603.1 / CR 603.6a / CR 603.2c).
        // Predicate gates on: entering the battlefield, Creature type,
        // controller match, NOT this card (CR 109.5 — "other"), BasePower ≤ 2.
        // ----------------------------------------------------------------
        var drawCondition = new BatchedTriggerCondition(Triggers.AfterZoneChange((e, _) =>
        {
            if (e.ToZone != ZoneType.Battlefield) return false;
            if (!CurrentCharacteristics.HasType(e.Card, CardType.Creature)) return false;
            if (!ReferenceEquals(e.Card.Controller, abilitySource.Controller ?? owner)) return false;
            if (ReferenceEquals(e.Card, abilitySource)) return false; // CR 109.5 — "other"
            if (e.Card is not Creature entering) return false;
            return entering.BasePower <= MaxTriggeringPower;
        }));

        var drawTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: drawCondition,
            effects: new IEffect[]
            {
                new Effect(
                    $"{CardName}: a small creature you control entered — draw {DrawCount}",
                    async rc => await Fx.DrawCardsAsync(rc.You(abilitySource), DrawCount, rc).ConfigureAwait(false)),
            },
            activeZones: new[] { ZoneType.Battlefield })
        {
            OnceEachTurnLine = "Whenever one or more other creatures you control with power 2 or less enter, draw a card.",
        };
        card.AddAbility(drawTrigger);
        triggers?.RegisterTriggeredAbility(drawTrigger);

        // ----------------------------------------------------------------
        // "When Enduring Innocence dies, if it was a creature, return it to
        //  the battlefield under its owner's control. It's an enchantment.
        //  (It's not a creature.)" (CR 603.6c / CR 700.4 / CR 701.20 /
        //  CR 205.2 / 613.1d). Identical machinery to Enduring Curiosity.
        // ----------------------------------------------------------------
        var diesTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnDiesAsACreature(card),
            effects: new IEffect[]
            {
                Majik.Core.Abilities.Effect.WithContext(
                    $"{CardName}: dies — if it was a creature, return it as a (non-creature) enchantment",
                    rc =>
                    {
                        if (rc.SourceIsStillThatCard(abilitySource, ZoneType.Graveyard))
                            ReturnAsEnchantment(abilitySource, ResolvingGame.Zones(rc, zoneService), ResolvingGame.Effects(rc, continuousEffects));
                    }),
            },
            activeZones: [ZoneType.Battlefield]);
        card.AddAbility(diesTrigger);
        triggers?.RegisterTriggeredAbility(diesTrigger);

        if (continuousEffects != null)
        {
            card.ActiveEffects = continuousEffects;
        }

        return card;
    }

    /// <summary>
    /// Resolve the dies trigger: if the card was a creature when it died,
    /// return it from the graveyard to the battlefield under its owner's
    /// control as an enchantment. Exposed for direct invocation by tests.
    /// </summary>
    public static void ReturnAsEnchantment(
        Permanent card,
        ZoneService? zoneService,
        ContinuousEffectsService? effects)
    {
        ArgumentNullException.ThrowIfNull(card);

        // CR 608.2 — the card must still be in the graveyard at resolution.
        if (card.Zone != ZoneType.Graveyard) return;

        var owner = card.Owner;
        if (owner == null) return;

        // CR 701.20 — graveyard → battlefield under its owner's control.
        Fx.ReturnFromGraveyardToBattlefield(card, owner, zoneService);
        if (card.Zone != ZoneType.Battlefield) return;

        // CR 205.1a, 613.1d, 611.2a — "It's an enchantment. (It's not a
        // creature.)": an effect on the object it returned as, until it leaves.
        effects?.Register(TypeEffects.NotACreature(card));
    }
}

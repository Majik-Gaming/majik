using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Marauding Mako (Outlaws of Thunder Junction,
/// {R}).
///
/// Creature — Shark Pirate 1/1. Oracle text (Scryfall, verified):
///   "Whenever you discard one or more cards, put that many +1/+1
///    counters on this creature.
///    Cycling {2} ({2}, Discard this card: Draw a card.)"
///
/// A red one-drop that snowballs every time its controller discards —
/// pairs naturally with rummage / loot / cycling effects (including its
/// OWN cycling, fired by another copy).
///
/// ## Shape source
/// Card identity (name, {R}, 1/1, Creature — Shark Pirate) is loaded from
/// <c>Majik.Core/CardData/Cards/marauding-mako.json</c> via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> and built
/// through <see cref="CardDefinitionFactory"/>. The discard trigger and
/// Cycling are attached in code below — the JSON ability schema does not
/// yet express a discard-linked counter trigger or keyword markers.
///
/// ## Implemented (v1)
///
/// - <b>1/1 Creature — Shark Pirate at {R}.</b>
///
/// - <b>Discard trigger (CR 603.2c, 701.9a).</b> "Whenever you discard one or
///   more cards, put that many +1/+1 counters on this creature." It watches
///   the discard itself (<see cref="Triggers.YouDiscardOneOrMore"/>): once for
///   the cards discarded together, wherever a replacement or madness sends
///   them, and "that many" is their number. Nothing gets the counters when the
///   Mako has left the battlefield (CR 400.7).
///
/// - <b>Cycling {2}</b> (CR 702.29) — routed through the shared
///   <see cref="CyclingFactory.Build"/> primitive with a generic {2}
///   <see cref="ManaCostCost"/>. The primitive attaches the
///   <see cref="ActivatedAbility"/> + a "Cycling" <see cref="KeywordAbility"/>
///   marker, layers <see cref="DiscardSelfCost"/> (CR 702.29a hand-zone
///   gate) on the cost stack, and on resolve draws a card then publishes
///   <see cref="CardCycledEvent"/>. NOTE: cycling discards the Mako ITSELF
///   from hand — a single Mako on the battlefield does not grow from its
///   own cycling (the card being cycled is in hand, not on the
///   battlefield, and Mako's trigger functions only from the battlefield
///   per CR 113.6). A separate Mako on the battlefield WOULD see the
///   cycling discard and grow (the discarded copy is its controller's
///   card).
///
/// CR rule references: 205.3m (Shark / Pirate subtypes), 603.2c (trigger),
/// 701.9a (discard), 122.1 / 614 (counters), 702.29 (Cycling).
/// </summary>
[CardName("Marauding Mako")]
public static class MaraudingMakoFactory
{
    public const string CardName = "Marauding Mako";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("marauding-mako");

    /// <summary>Cycling cost — {2} generic (CR 702.29).</summary>
    public const string CyclingCost = "{2}";

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.YouDiscardOneOrMore(),
            effects: new IEffect[]
            {
                Effect.WithContext(
                    $"{CardName}: put that many +1/+1 counters on it (you discarded one or more cards)",
                    static rc =>
                    {
                        if (rc.Source is { } mako && rc.SourceIsStillThatPermanent(mako))
                            CountersService.Add(mako, CounterType.PlusOnePlusOne, rc.TriggeringAmount ?? 0,
                                ResolvingGame.Replacements(rc), ResolvingGame.EventBus(rc, null));
                    }),
            },
            activeZones: new[] { ZoneType.Battlefield }));

        // Cycling {2} — CR 702.29. The shared CyclingFactory appends the
        // discard-this-card cost and publishes the cycled event.
        CyclingFactory.Build(card, new ManaCostCost(CyclingCost), eventBus: null);

        return card;
    }
}

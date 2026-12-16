using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Ichorclaw Myr (Scars of Mirrodin, {2}).
///
/// Artifact Creature — Phyrexian Myr 1/1. Oracle text (verified against
/// Scryfall 2026-06-02):
///   "Infect (This creature deals damage to creatures in the form of -1/-1
///    counters and to players in the form of poison counters.)
///    Whenever this creature becomes blocked, it gets +2/+2 until end of
///    turn."
///
/// ## Shape source
/// Card identity (name, {2}, 1/1, Artifact Creature — Phyrexian Myr) is loaded
/// from <c>Majik.Core/CardData/Cards/ichorclaw-myr.json</c> via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> and built through
/// <see cref="CardDefinitionFactory.Build"/> — same JSON-driven posture as
/// <see cref="PlatedGeopedeFactory"/> / <see cref="BottleGnomesFactory"/>. The
/// "Creature" type is listed first so <see cref="CardDefinitionFactory.Build"/>
/// materialises a <see cref="Creature"/>; the JSON's <c>types</c> array also
/// carries Artifact (CR 205.2a — a permanent can have multiple card types) so
/// artifact-matters effects see it. Infect + the becomes-blocked pump trigger
/// are layered on in code below.
///
/// ## Implemented (v1)
/// - 1/1 Artifact Creature — Phyrexian Myr at {2}, owner / controller wired.
/// - <b>Infect (CR 702.90)</b> — attached as a <see cref="KeywordAbility"/>
///   marker. The damage-replacement primitive (poison counters to players,
///   -1/-1 counters to creatures) is engine-side; this factory contributes a
///   structurally correct marker so combat / damage code can consult it once
///   the replacement lands. Same posture as
///   <see cref="GlistenerElfFactory"/> / <see cref="PlagueStingerFactory"/>.
/// - <b>"Whenever this creature becomes blocked, it gets +2/+2 until end of
///   turn" (CR 509.3c)</b>: a <see cref="TriggeredAbility"/> on
///   <see cref="Triggers.BecomesBlockedSelf"/>: once as it becomes blocked,
///   however many creatures block it, also when the blocker is put onto the
///   battlefield blocking. "It" is the object the firing names (CR 400.7).
///
/// ## Overloads
/// - <see cref="Create(Player)"/> — shape-only (no trigger-manager wiring).
///   Suitable for identity tests and the <see cref="NamedCardFactory"/>
///   dispatcher.
/// - <see cref="Create(Player, TriggerManager?)"/> — attaches the
///   becomes-blocked trigger to a <see cref="TriggerManager"/> for live firing.
/// </summary>
[CardName("Ichorclaw Myr")]
public static class IchorclawMyrFactory
{
    public const string CardName = "Ichorclaw Myr";
    public const string Slug = "ichorclaw-myr";
    public const int Power = 1;
    public const int Toughness = 1;

    /// <summary>Layer 7c +P/+T magnitude granted when the Myr becomes blocked
    /// (CR 613.1g).</summary>
    public const int PumpAmount = 2;

    /// <summary>
    /// Construct Ichorclaw Myr with no live <see cref="TriggerManager"/>
    /// wiring. Infect + the becomes-blocked trigger are attached for shape
    /// inspection; the trigger is not registered with a bus. Suitable for
    /// identity / dispatcher tests. This is the overload
    /// <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Creature Create(Player owner) => Create(owner, triggers: null);

    /// <summary>
    /// Construct Ichorclaw Myr. When <paramref name="triggers"/> is supplied
    /// the becomes-blocked trigger is registered so this Myr becoming blocked
    /// automatically queues the +2/+2 ability.
    /// </summary>
    public static Creature Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Artifact
        // Creature — Phyrexian Myr, {2}, 1/1). The JSON carries no abilities —
        // Infect + the becomes-blocked trigger are layered on below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.90 — Infect keyword marker. The damage-replacement primitive
        // (poison counters on players, -1/-1 counters on creatures) is
        // engine-side; this factory exposes the marker so combat code can
        // consult it once the replacement lands. Same posture as Glistener Elf.
        card.AddAbility(new KeywordAbility("Infect", card, owner));

        // CR 509.3c — "Whenever this creature becomes blocked, it gets +2/+2
        // until end of turn" (layer 7c, CR 613.4c; CR 514.2).
        var amount = new QuantityDef.Fixed(PumpAmount);
        var bonus = new EffectDef.ModifyPt(new Affected.TriggeringPermanent(), amount, amount, DurationDef.UntilEndOfTurn);
        var pumpEffect = new Effect(
            $"{CardName}: becomes blocked — this creature gets +{PumpAmount}/+{PumpAmount} until end of turn",
            context => bonus.Resolve(new EffectContext(context, context.SourceCard)));

        var becomesBlockedTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.BecomesBlockedSelf(),
            effects: new IEffect[] { pumpEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(becomesBlockedTrigger);
        triggers?.RegisterTriggeredAbility(becomesBlockedTrigger);

        return card;
    }
}

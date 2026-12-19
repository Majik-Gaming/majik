using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using CardDefinition = Majik.Core.CardData.Definitions.CardDefinition;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Garruk's Uprising (Lorwyn Eclipsed Commander / many
/// reprints — Enchantment {2}{G}).
///
/// Oracle text (verified against Scryfall 2026-06-24):
///   "When this enchantment enters, if you control a creature with power 4 or
///    greater, draw a card.
///    Creatures you control have trample. (Each of those creatures can deal
///    excess combat damage to the player or planeswalker it's attacking.)
///    Whenever a creature you control with power 4 or greater enters, draw a
///    card."
///
/// The base shape (name, single Enchantment card type, {2}{G}, green) is
/// materialised from the embedded JSON definition (<c>garruks-uprising.json</c>)
/// via <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/> — same posture as
/// <see cref="AnthemOfChampionsFactory"/>. The static trample grant and the two
/// draw triggers are layered on here because the JSON
/// <c>AbilityDefinition</c> schema doesn't express continuous keyword-grant
/// statics or triggered abilities.
///
/// ## Implemented (v1)
/// - Card identity: Enchantment, mana cost {2}{G}, owner / controller wiring.
/// - <b>Static "Creatures you control have trample"</b> is installed by the shared static bonus frame.
///   The frame follows the current controller and removes the grant when the enchantment leaves (CR 109.5, 611.3, 613.1f).
/// - <b>ETB intervening-if draw</b> (CR 603.4): "When this enchantment enters,
///   if you control a creature with power 4 or greater, draw a card." Wired as
///   an ETB <see cref="TriggeredAbility"/> with condition
///   <see cref="Triggers.OnEnterBattlefieldSelf"/> and an
///   <c>interveningIf</c> gate (<see cref="ControlsPower4Creature"/>) re-checked
///   on resolution. Effect draws one card under the controller via
///   <see cref="Majik.Core.Primitives.Fx.DrawCards"/> (replacement-bus aware).
///   Same structural shape as <see cref="DominatorDroneFactory"/>'s ETB drain.
/// - <b>Power-4-creature-enters draw trigger</b> uses the shared entry frame. It reads the entering object's
///   effective type and power under the source's controller (CR 109.5, 603.6a).
///
/// </summary>
[CardName("Garruk's Uprising")]
public static class GarruksUprisingFactory
{
    public const string CardName = "Garruk's Uprising";
    public const string Slug = "garruks-uprising";

    /// <summary>CR 208.3 — the printed "power 4 or greater" threshold.</summary>
    private const int PowerThreshold = 4;

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource(Slug);

    private static readonly TriggeredAbilityDef CreatureEntry = new(
        new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(PowerThreshold)),
        new EffectDef.Draw(new QuantityDef.Fixed(1)));

    public static Enchantment Create(CardBuildContext context) =>
        Create(context.Owner, context.Services.Effects, context.Services.Triggers);

    /// <summary>
    /// Construct Garruk's Uprising with no live wiring. The static trample grant
    /// is NOT registered (no layers service), and the two draw triggers are
    /// attached structurally but NOT enrolled with a <see cref="TriggerManager"/>.
    /// Suitable for shape / dispatcher tests. This is the overload
    /// <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Enchantment Create(Player owner)
        => Create(owner, continuousEffects: null, triggers: null);

    /// <summary>
    /// Construct a fully-wired Garruk's Uprising. When
    /// <paramref name="continuousEffects"/> is supplied, the "Creatures you
    /// control have trample" static is registered against the layers service.
    /// When <paramref name="triggers"/> is supplied, both draw triggers are
    /// enrolled so the matching battlefield-entry events surface them as pending.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="continuousEffects">Layers service to register the trample
    /// grant against. May be null — no live grant.</param>
    /// <param name="triggers">Trigger manager for the two draw triggers. May be
    /// null — triggers attach structurally but are not enrolled.</param>
    internal static Enchantment Create(
        Player owner,
        ContinuousEffectsService? continuousEffects,
        TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape (name, Enchantment, {2}{G}, green) from the embedded JSON.
        var card = (Enchantment)CardDefinitionFactory.Build(Definition, owner);
        Permanent abilitySource = card;
        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // CR 613.1f, 702.19. Creatures you control have trample.
        // ----------------------------------------------------------------
        if (continuousEffects is not null)
            new FrameBuildContext(card, 0, continuousEffects).AddStatic(StaticBonusFamily.GroupKeyword("Trample"));

        // ----------------------------------------------------------------
        // Intervening-if gate for the ETB draw (CR 603.4 / 208.3).
        // "you control a creature with power 4 or greater" — read each
        // candidate's LIVE power (layer-applied, CR 208.3) so anthems /
        // counters count.
        // ----------------------------------------------------------------
        bool ControlsPower4Creature()
        {
            var controller = abilitySource.Controller ?? owner;
            return controller.Zones.Battlefield.GetCards()
                .OfType<Creature>()
                .Any(c => c.Power >= PowerThreshold);
        }

        // ----------------------------------------------------------------
        // Trigger 1 — ETB intervening-if draw (CR 603.4).
        //   "When this enchantment enters, if you control a creature with
        //    power 4 or greater, draw a card."
        // ----------------------------------------------------------------
        var etbDrawEffect = Effect.WithContext(
            $"{CardName}: draw a card (ETB, if you control a creature with power {PowerThreshold}+)",
            rc =>
            {
                var controller = rc.You(abilitySource);
                Majik.Core.Primitives.Fx.DrawCards(controller, 1);
            });

        var etbTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnEnterBattlefieldSelf(card),
            effects: new IEffect[] { etbDrawEffect },
            interveningIf: ControlsPower4Creature,
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(etbTrigger);
        triggers?.RegisterTriggeredAbility(etbTrigger);

        var entersTrigger = CreatureEntry.Build(card, owner);
        card.AddAbility(entersTrigger);
        triggers?.RegisterTriggeredAbility(entersTrigger);

        return card;
    }
}

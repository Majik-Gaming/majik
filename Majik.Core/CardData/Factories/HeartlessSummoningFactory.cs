using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Heartless Summoning (Innistrad, {1}{B}).
///
/// Enchantment. Oracle text:
///   "Creature spells you cast cost {2} less to cast.
///    Creatures you control get -1/-1."
///
/// ## Implemented (v1)
/// - Card identity: Enchantment, mana cost {1}{B}, owner / controller wiring.
/// - <b>Creature-spell cost reduction (CR 118.7)</b>: registered as a
///   <see cref="CostModifierAbility"/> with
///   <c>predicate: c =&gt; c.HasType(CardType.Creature)</c> and
///   <c>reduction: 2</c>. <see cref="CostReduction.GetEffectiveCost"/>
///   scans the caster's battlefield for these abilities at cost-calc time
///   and folds the {2} reduction into the spell's generic-mana cost.
///   Coloured pips are untouched (CR 118.7a) and the cost floors at zero.
///   Two copies of Heartless Summoning stack additively to {4} less.
/// - <b>Anthem (-1/-1) to all creatures you control</b>: registered as a
///   <see cref="ControllerCreatureAnthemEffect"/> static at Layer 7c
///   (CR 613.7c). Symmetric on the controller's side — every creature
///   they control gets -1/-1; opponents' creatures are unaffected.
///   <see cref="ContinuousEffect.IsActive"/> short-circuits when Heartless
///   Summoning isn't on the battlefield so the penalty lifts on LTB.
///   Heartless Summoning itself is an Enchantment (not a Creature), so
///   the includeSelf question doesn't apply.
///
/// ## Deferred (v1 gaps)
/// - <b>LTB unregister</b>: the registered effect stays on the
///   <see cref="ContinuousEffectsService"/> across zone changes;
///   <see cref="ContinuousEffect.IsActive"/> gates it off when the source
///   isn't on the battlefield, but a future Prune pass could drop the
///   entry. Same shape as Goblin Chieftain / Engineered Plague.
/// - <b>Control-change re-evaluation</b>: controller is captured at
///   register time. Mind Control on Heartless Summoning won't currently
///   flip the affected side.
/// </summary>
[CardName("Heartless Summoning")]
public static class HeartlessSummoningFactory
{
    private static readonly Majik.Core.Definitions.CostModifierDef PrintedReduction =
        Majik.Core.CardText.Families.CostModifierFamily.ReadPrinted(1, "Creature spells you cast cost {2} less to cast.");

    public const string CardName = "Heartless Summoning";
    public const string Cost = "{1}{B}";

    /// <summary>
    /// Generic-mana reduction granted to creature spells the controller
    /// casts. Exposed for tests / docs.
    /// </summary>
    public const int CreatureCostReduction = 2;

    /// <summary>
    /// Construct Heartless Summoning without live continuous-effects
    /// wiring. The <see cref="CostModifierAbility"/> is always wired
    /// on the card (it's consulted via the card's ability list by
    /// <see cref="CostReduction.GetEffectiveCost"/>); the -1/-1 anthem
    /// requires a live <see cref="ContinuousEffectsService"/> to take
    /// effect. Suitable for dispatcher / shape tests.
    /// </summary>
    public static Enchantment Create(Player owner)
        => Create(owner, continuousEffects: null);

    /// <summary>
    /// Construct a fully-wired Heartless Summoning. When
    /// <paramref name="continuousEffects"/> is supplied, the -1/-1 anthem
    /// against the controller's creatures is registered against the layers
    /// service. The cost reducer is always wired on the card.
    /// </summary>
    public static Enchantment Create(Player owner, ContinuousEffectsService? continuousEffects)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(CardName, Cost);
        card.SetOwner(owner);
        card.SetController(owner);

        Majik.Core.CardText.Families.CostModifierFamily.Materialize(card, PrintedReduction);

        if (continuousEffects != null)
        {
            // CR 613.7c — "Creatures you control get -1/-1." Layer 7c P/T
            // modification scoped to the source's controller. The custom
            // ContinuousEffect below covers the "no subtype filter" case
            // that LordStaticEffect doesn't (LordStaticEffect always
            // requires a matchingSubtype).
            continuousEffects.Register(new ControllerCreatureAnthemEffect(
                source: card, power: -1, toughness: -1));
        }

        return card;
    }
}


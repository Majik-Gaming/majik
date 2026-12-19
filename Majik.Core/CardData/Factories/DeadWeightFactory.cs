using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Dead Weight (Innistrad, {B}).
///
/// Enchantment — Aura. Oracle text:
///   "Enchant creature."
///   "Enchanted creature gets -2/-2."
///
/// ## Implementation
///
/// - Aura subtype + {B} mana cost.
/// - Cast-time targeting via <see cref="AuraSpellDefinitionBuilder"/>:
///   "Enchant creature" → any creature on the battlefield is a legal
///   target (CR 702.5b). BotIntent.Removal signals the debuff intent.
/// - Static "enchanted creature gets -2/-2" while Dead Weight is on the
///   battlefield and attached (CR 611.3a, 613.4c).
/// </summary>
[CardName("Dead Weight")]
public static class DeadWeightFactory
{
    public const string CardName = "Dead Weight";
    public const string PrintedManaCost = "{B}";
    public const int PowerModifier = -2;
    public const int ToughnessModifier = -2;

    /// <summary>
    /// Constructs a Dead Weight with card identity only (no continuous
    /// effect registered). Suitable for shape/dispatcher tests.
    /// </summary>
    public static Enchantment Create(Player owner) =>
        Create(owner, continuousEffects: null);

    /// <summary>
    /// Constructs a Dead Weight. When
    /// <paramref name="continuousEffects"/> is supplied, the -2/-2
    /// debuff is registered against the service while on the battlefield (CR 611.3a, 613.4c).
    /// </summary>
    public static Enchantment Create(
        Player owner,
        ContinuousEffectsService? continuousEffects)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(
            CardName,
            PrintedManaCost,
            supertypes: null,
            subtypes: new[] { CardSubtype.Aura });
        card.SetOwner(owner);
        card.SetController(owner);

        if (continuousEffects is not null)
            StaticBonusFamily.Bind(new(card, faceOrdinal: 0, effects: continuousEffects),
                (PowerModifier, ToughnessModifier), []);

        return card;
    }

    /// <summary>
    /// Build the cast-time <see cref="SpellDefinition"/> for Dead Weight.
    /// "Enchant creature" — any creature on the supplied battlefield is a
    /// legal target (CR 702.5b). BotIntent.Removal signals that this is a
    /// debuff attachment.
    /// CR 303.4f — on resolve the aura enters the battlefield already
    /// attached to the chosen target.
    /// </summary>
    public static SpellDefinition BuildSpellDefinition(
        Enchantment aura,
        IEnumerable<Permanent> battlefield)
    {
        ArgumentNullException.ThrowIfNull(aura);
        ArgumentNullException.ThrowIfNull(battlefield);

        return AuraSpellDefinitionBuilder.ForAura(
            aura,
            targetDescription: "target creature",
            battlefield: battlefield,
            predicate: static p => p.HasType(CardType.Creature),
            intent: BotIntent.Removal);
    }
}

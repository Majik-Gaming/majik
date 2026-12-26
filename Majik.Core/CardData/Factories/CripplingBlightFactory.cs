using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Crippling Blight, {B} Enchantment — Aura: "Enchant creature / Enchanted
/// creature gets -1/-1 and can't block." CR 613.4c (layer 7c) and CR 509.1b.
/// </summary>
[CardName("Crippling Blight")]
public static class CripplingBlightFactory
{
    public const string CardName = "Crippling Blight";
    public const string PrintedManaCost = "{B}";
    public const int PowerModifier = -1;
    public const int ToughnessModifier = -1;

    public static Enchantment Create(CardBuildContext ctx)
    {
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, static source =>
            PtEffects.AttachedBoost(source, PowerModifier, ToughnessModifier));
        ctx.ContinuousEffectWhileOnBattlefield(card, CombatRestriction.CannotBlock, Selector.AttachedTo);
        return card;
    }

    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(CardName, PrintedManaCost, subtypes: [CardSubtype.Aura]);
        card.SetOwner(owner);
        card.SetController(owner);
        return card;
    }

    /// <summary>
    /// Build the cast-time <see cref="SpellDefinition"/> for Crippling Blight.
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
            predicate: static p => CurrentCharacteristics.HasType(p, CardType.Creature),
            intent: BotIntent.Removal);
    }
}

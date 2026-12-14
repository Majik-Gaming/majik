using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Bound in Gold, {2}{W} Enchantment — Aura: "Enchant permanent / Enchanted permanent can't attack,
/// block, or crew Vehicles, and its activated abilities can't be activated unless they're mana
/// abilities." CR 508.1c, 509.1b, 702.122a, 602.5, 605.1a and 606.3.
/// </summary>
[CardName("Bound in Gold")]
public static class BoundInGoldFactory
{
    public const string CardName = "Bound in Gold";
    public const string PrintedManaCost = "{2}{W}";

    public static Enchantment Create(CardBuildContext ctx)
    {
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, CombatRestriction.CannotAttack, Selector.AttachedTo);
        ctx.ContinuousEffectWhileOnBattlefield(card, CombatRestriction.CannotBlock, Selector.AttachedTo);
        ctx.ContinuousEffectWhileOnBattlefield(card, static source =>
            RuleEffects.StaticCantCrew(source, Selector.AttachedTo));
        ctx.WhileOnBattlefield(card, static (aura, _) => StaticActivationRestriction.Register(
            aura, static (c, source) => ReferenceEquals(c, source?.AttachedTo), includeManaAbilities: false));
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
    /// Build the cast-time <see cref="SpellDefinition"/> for Bound in Gold. "Enchant permanent": every
    /// permanent on the battlefield is a legal target (CR 303.4a, 702.5a).
    /// </summary>
    public static SpellDefinition BuildSpellDefinition(
        Enchantment aura,
        IEnumerable<Permanent> battlefield)
    {
        ArgumentNullException.ThrowIfNull(aura);
        ArgumentNullException.ThrowIfNull(battlefield);

        return AuraSpellDefinitionBuilder.ForAura(
            aura,
            targetDescription: "target permanent",
            battlefield: battlefield,
            predicate: static _ => true);
    }
}

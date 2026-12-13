using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Sea's Claim, {U} Enchantment — Aura: "Enchant land / Enchanted land is an
/// Island." CR 305.7 / 613.1d, as <see cref="SpreadingSeasFactory"/> without
/// the draw.
/// </summary>
[CardName("Sea's Claim")]
public static class SeasClaimFactory
{
    public const string CardName = "Sea's Claim";
    public const string Cost = "{U}";

    /// <summary>
    /// Printed oracle text. <see cref="AuraEnchantClauseParser"/> derives
    /// the cast-time target predicate from the "Enchant land" line.
    /// </summary>
    public const string OracleText =
        "Enchant land\n" +
        "Enchanted land is an Island.";

    public static Enchantment Create(CardBuildContext ctx)
    {
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, static source =>
            TypeEffects.SetLandTypes(source, Selector.AttachedTo, [CardSubtype.Island]));
        return card;
    }

    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(CardName, Cost, subtypes: [CardSubtype.Aura]);
        card.SetOwner(owner);
        card.SetController(owner);
        return card;
    }

    /// <summary>
    /// Build the cast-time <see cref="SpellDefinition"/> for Sea's Claim
    /// — "Enchant land" → single <see cref="Land"/> target (CR 702.5b). On
    /// resolution the Aura enters attached to it (CR 303.4f).
    /// </summary>
    /// <param name="aura">The Sea's Claim permanent being cast.</param>
    /// <param name="battlefield">Current battlefield permanents — the
    /// candidate pool is filtered to those that are Lands.</param>
    public static SpellDefinition BuildSpellDefinition(
        Enchantment aura,
        IEnumerable<Permanent> battlefield)
    {
        ArgumentNullException.ThrowIfNull(aura);
        ArgumentNullException.ThrowIfNull(battlefield);

        return AuraSpellDefinitionBuilder.ForAuraFromOracle(
            aura,
            OracleText,
            battlefield);
    }
}

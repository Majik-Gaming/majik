using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Spreading Seas, {1}{U} Enchantment — Aura:
/// "Enchant land / When this Aura enters, draw a card. /
/// Enchanted land is an Island."
///
/// CR 305.7 / 613.1d — the land's types become Island while the Aura is on the
/// battlefield, so it loses its rules-text abilities and gets the Island's mana
/// ability (CR 305.6).
/// </summary>
[CardName("Spreading Seas")]
public static class SpreadingSeasFactory
{
    public const string CardName = "Spreading Seas";
    public const string Cost = "{1}{U}";

    /// <summary>
    /// Printed oracle text. Source of truth for the "Enchant land" clause
    /// — <see cref="AuraEnchantClauseParser"/> derives the cast-time target
    /// predicate from this line so we don't have to hand-wire it.
    /// </summary>
    public const string OracleText =
        "Enchant land\n" +
        "When this Aura enters, draw a card.\n" +
        "Enchanted land is an Island and has \"{T}: Add {U}\".";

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

        // CR 603.6a; "you" is the ability's controller (CR 109.5, 603.3a).
        var draw = new Effect("Draw a card.", static async rc =>
            await Fx.DrawCardsAsync(rc.You(rc.Source!), 1, rc).ConfigureAwait(false));
        card.AddAbility(new TriggeredAbility(card, owner, Triggers.OnEnterBattlefieldSelf(card),
            effects: [draw], activeZones: [ZoneType.Battlefield]));
        return card;
    }

    /// <summary>
    /// Build the cast-time <see cref="SpellDefinition"/> for Spreading
    /// Seas — "Enchant land" → single <see cref="Land"/> target (CR 702.5b).
    /// On resolution the Aura enters attached to it (CR 303.4f).
    /// </summary>
    /// <param name="aura">The Spreading Seas permanent being cast.</param>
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

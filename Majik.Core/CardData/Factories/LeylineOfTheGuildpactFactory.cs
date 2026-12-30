using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Leyline of the Guildpact — {G/W}{G/U}{B/G}{R/G} Enchantment.
///   "If this card is in your opening hand, you may begin the game with it on
///    the battlefield.
///    Each nonland permanent you control is all colors.
///    Lands you control are every basic land type in addition to their other
///    types."
///
/// The colours are a layer 5 effect and the land types a layer 4 effect (CR
/// 613.1d-e), as data, while it is on the battlefield; each basic land type
/// brings its mana ability (CR 305.6).
/// </summary>
[CardName("Leyline of the Guildpact")]
public static class LeylineOfTheGuildpactFactory
{
    public const string CardName = "Leyline of the Guildpact";
    public const string PrintedManaCost = "{G/W}{G/U}{B/G}{R/G}";

    public static Enchantment Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, static source => TypeEffects.AddSubtypesToPermanents(
            source, ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl, BasicLandManaColors.Types));
        ctx.ContinuousEffectWhileOnBattlefield(card, static card => ColorEffects.AllColors(
            card, Selector.Permanents(!ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl)));
        return card;
    }

    /// <summary>The card with no game: the static abilities apply to nothing.</summary>
    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(CardName, PrintedManaCost, supertypes: null, subtypes: null);
        card.SetOwner(owner);
        card.SetController(owner);
        card.AddAbility(new OpeningHandAbility(new OpeningHandActionDef(), card));
        return card;
    }
}

using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Gravecrawler (Dark Ascension, {B}).
///
/// Creature — Zombie 2/1. Oracle text:
///   "Gravecrawler can't block.
///    You may cast Gravecrawler from your graveyard as long as you control
///    a Zombie."
///
/// ## Implemented (v1)
///
/// - 2/1 Zombie with mana cost {B}, owner / controller stamped.
/// - <b>Can't block (CR 509.1b)</b> — <see cref="CombatAbilities.CantBlock"/> is read through layer 6.
///
/// ## Deferred (v1 gaps)
///
/// - <b>"You may cast Gravecrawler from your graveyard as long as you
///   control a Zombie." (CR 112.6 / CR 113.6 — alternate playable zone +
///   predicate gate)</b>: the engine has no general
///   <c>Card.GrantPlayCastFromGraveyard</c> primitive yet, and the only
///   precedents (Snapcaster Mage / Lurrus / Past in Flames /
///   Flashback / Demilich / Wrenn and Six) all route through the
///   <see cref="Majik.Core.Costs.FlashbackAlternativeCost"/> or a card-
///   specific runtime grant rather than a "cast from graveyard at printed
///   mana cost" primitive. Adding a general
///   <c>RuntimeGraveyardCastPredicate</c> surface — gated on a controller
///   predicate (e.g. "you control a Zombie") and routing back through
///   <see cref="Majik.Core.Game.SpellCastFlow.CastAsync"/> with a
///   graveyard-zoned cast — is a follow-up primitive PR that lights up
///   Gravecrawler + a future Bloodghast (landfall return is different —
///   Bloodghast doesn't cast from graveyard, it returns directly via
///   trigger) + Squee, Goblin Nabob / Squee, the Immortal / Reassembling
///   Skeleton / etc. The factory ships shape + can't-block today; when the
///   primitive lands, this factory grows a <c>WireCastFromGraveyard(card,
///   () => controller.Zones.Battlefield.GetCards().Any(c =>
///   c.HasSubtype(CardSubtype.Zombie)))</c> call alongside the existing
///   can't-block registration.
/// </summary>
[CardName("Gravecrawler")]
public static class GravecrawlerFactory
{
    public const string CardName = "Gravecrawler";
    public const string PrintedManaCost = "{B}";
    public const int Power = 2;
    public const int Toughness = 1;

    /// <summary>
    /// Construct Gravecrawler for the named card dispatcher.
    /// </summary>
    public static Creature Create(Player owner) => Create(owner, effects: null);

    /// <summary>
    /// Construct Gravecrawler with its intrinsic blocking restriction.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="effects">The calling factory’s effects service.</param>
    public static Creature Create(Player owner, ContinuousEffectsService? effects)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Zombie });

        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new KeywordAbility(CombatAbilities.CantBlock, card, owner));

        // "You may cast Gravecrawler from your graveyard as long as you
        // control a Zombie." — DEFERRED. See class xmldoc Deferred section
        // for the primitive gap. The card ships with can't-block enforced
        // and the graveyard-cast clause inert until the primitive lands.

        return card;
    }
}

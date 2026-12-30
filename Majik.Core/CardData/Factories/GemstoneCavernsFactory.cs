using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Gemstone Caverns (Coldsnap).
///
/// Legendary Land. Oracle text (verified against Scryfall 2026-05-29):
///   "If this card is in your opening hand and you're not the starting
///    player, you may begin the game with Gemstone Caverns on the
///    battlefield with a luck counter on it. If you do, exile a card from
///    your hand.
///    {T}: Add {C}. If Gemstone Caverns has a luck counter on it, instead
///    add one mana of any color."
///
/// ## Why a hand-coded factory (not a JSON definition)
///
/// The data-driven <see cref="Majik.Core.CardData.Definitions.ManaAbilityDefinition"/>
/// schema only carries a fixed <c>produces</c> colour — it has no field for a
/// counter-conditional "instead add one mana of any color" replacement
/// (CR 605.1) nor for the opening-hand luck-counter start clause. A JSON-only
/// definition would silently drop both riders. So this card follows the
/// proven hand-coded land analogues — Gemstone Mine (counter-gated mana,
/// <see cref="GemstoneMineFactory"/>), Cavern of Souls ({C} + five-colour
/// any-colour, <see cref="CavernOfSoulsFactory"/>), and the Verge cycle
/// (<see cref="ThornspireVergeFactory"/>, <c>canActivateCheck</c>-gated
/// colour abilities).
///
/// ## Implemented (v1)
/// - Legendary nonbasic Land with correct identity / owner / controller.
/// - <b>{T}: Add {C}</b> — a single <see cref="ManaAbility"/> producing {C},
///   gated to activate ONLY while Gemstone Caverns has no luck counter on it.
/// - <b>"If Gemstone Caverns has a luck counter on it, instead add one mana
///   of any color"</b> — modelled as five <see cref="ManaAbility"/> instances
///   (one per WUBRG), each gated to activate ONLY while a luck counter is
///   present (CR 605.1; same five-colour "any color" pattern as Cavern of
///   Souls / Gemstone Mine / City of Brass). The {C} and the any-colour set
///   are mutually exclusive via the luck-counter predicate — exactly one set
///   is live at a time, faithfully modelling the printed "instead" replacement
///   without a single modal-colour ability (which the engine does not have).
///
/// ## Deferred (v1 gaps)
/// - <b>Opening-hand luck-counter start</b>: "If this card is in your opening
///   hand and you're not the starting player, you may begin the game with
///   Gemstone Caverns on the battlefield with a luck counter on it. If you do,
///   exile a card from your hand." This is an action from the opening hand (CR 103.6), but
///   <see cref="OpeningHandAbility"/> does not model (1) the "you're not the starting player" gate,
///   (2) the luck counter it enters with and (3) exiling a card from the hand. The card carries the marker
///   <see cref="OpeningHandStartKeyword"/> until it does.
/// - <b>Single modal-colour mana ability</b>: "add one mana of any color" is
///   five separate <see cref="ManaAbility"/> instances — same posture as
///   Cavern of Souls / Gemstone Mine / City of Brass.
/// </summary>
[CardName("Gemstone Caverns")]
public static class GemstoneCavernsFactory
{
    public const string CardName = "Gemstone Caverns";

    /// <summary>Marker keyword for the opening-hand action not built yet (CR 103.6). See class xmldoc.</summary>
    public const string OpeningHandStartKeyword = "GemstoneCavernsOpeningHandStart";

    /// <summary>
    /// Construct Gemstone Caverns owned and controlled by <paramref name="owner"/>.
    /// </summary>
    public static Land Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Legendary nonbasic land, no printed subtype.
        var land = new Land(CardName, supertypes: new[] { CardSupertype.Legendary }, subtypes: null);
        land.SetOwner(owner);
        land.SetController(owner);

        // ----------------------------------------------------------------
        // Opening-hand luck-counter start (CR 103.6): not built, marked. See class xmldoc.
        // ----------------------------------------------------------------
        land.AddAbility(new KeywordAbility(OpeningHandStartKeyword, land, owner));

        OracleManaBinder.BindCounterOutput(land, owner, ManaCost.Parse("C"), CounterType.Luck);

        return land;
    }

}

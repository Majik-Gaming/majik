using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Cabal Coffers (Torment / reprints).
///
/// Land. Oracle text:
///   "{2}, {T}: Add {B} for each Swamp you control."
///
/// Scryfall-confirmed type line: Land (no basic supertype, no subtypes).
/// Cabal Coffers is NOT a Swamp itself — it does not count toward its own
/// ability (CR 305.6 — the Swamp subtype is a printed land subtype; Cabal
/// Coffers has none).
///
/// ## Implemented (v1)
/// - Land identity (non-basic, no supertypes, no subtypes).
/// - <b>NO basic mana ability</b>: Cabal Coffers has NO "{T}: Add {C}" or
///   similar tap-alone ability. The only ability is the {2},{T} ability
///   described below. Tests assert the absence of a basic-mana ability.
/// - <b>{2}, {T}: Add {B} for each Swamp you control.</b>
///   <see cref="ManaAbility"/> checks and pays the declared {2} from its
///   controller's pool. The generator reads the controller's Swamps (CR 109.5, 605.3).
///
/// ## Swamp count (CR 305.6)
/// Counts permanents
/// the controller controls that have the <see cref="CardSubtype.Swamp"/>
/// subtype. Snow-covered Swamps count; Cabal Coffers itself does not (no
/// Swamp subtype).
///
/// ## Zero-Swamp activation (CR 605.2)
/// Activating a mana ability is legal even when the net mana produced is
/// zero. With 0 Swamps the generator returns <see cref="ManaCost.Zero"/>
/// and the pool gains nothing. The {2} was still paid and the land is still
/// tapped. This is intentional and correct.
///
/// ## Deferred (v1 gaps)
/// - <b>N × {B} as concatenated string</b>: <see cref="ManaCost"/> has no
///   native "N black pips" constructor; <see cref="BuildBlackMana"/> builds
///   a string <c>"{B}{B}…"</c> and parses it. Functionally correct; a
///   future <c>ManaCost.BlackMana(n)</c> factory method would be tidier.
/// - <b>Bot policy</b>: the MonoBlack Midrange bot will discover this via
///   the existing <see cref="Majik.Bot.Decks.MonoBlackMidrangeDeck"/> deck
///   list; EV scoring for the {2},{T} activation is inherited from the
///   generic "add mana" bot policy (ManaAbility activation).
/// </summary>
[CardName("Cabal Coffers")]
public static class CabalCoffersFactory
{
    public const string CardName = "Cabal Coffers";

    private static readonly ManaCost TapAdditionalCost = ManaCost.Parse("2");

    /// <summary>
    /// Construct a Cabal Coffers owned and controlled by
    /// <paramref name="owner"/>.
    /// </summary>
    public static Land Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var land = new Land(CardName);
        Permanent abilitySource = land;
        land.SetOwner(owner);
        land.SetController(owner);

        // ----------------------------------------------------------------
        // {2}, {T}: Add {B} for each Swamp you control.
        //
        // CR 605.1 — mana ability (produces mana, no target, doesn't use
        // the stack). The {2} is an additional mana cost paid as part of
        // the activation alongside the {T}, declared via the dynamic-mana +
        // additionalCostPayer ctor (deferral #2) so it composes cleanly with
        // the Func<ManaCost> Swamp-counting generator instead of being inlined
        // inside the generator lambda.
        //
        // ----------------------------------------------------------------
        land.AddAbility(new ManaAbility(
            source: land,
            controller: owner,
            manaGenerator: ManaRead.Battlefield(abilitySource, cards => CabalCoffersFactory.BuildBlackMana(
                CountSwampsOnBattlefield(cards))),
            canActivateCheck: null,
            additionalCostPayer: ManaAbilityCosts.PayMana(TapAdditionalCost)));

        return land;
    }

    /// <summary>
    /// Count how many Swamps <paramref name="controller"/> currently
    /// controls.
    /// (CR 305.6 — Swamp subtype on a land the controller controls).
    /// Exposed as a public helper for tests and bot policies.
    /// Returns 0 for null input.
    /// </summary>
    public static int CountSwamps(Player controller)
    {
        if (controller == null) return 0;
        return CountSwampsOnBattlefield(controller.Zones.Battlefield.GetCards());
    }

    internal static int CountSwampsOnBattlefield(IEnumerable<ICard> cards)
    {
        return cards.OfType<Card>()
            .Count(c => CurrentCharacteristics.HasType(c, CardType.Land) && CurrentCharacteristics.HasSubtype(c, CardSubtype.Swamp));
    }

    /// <summary>
    /// Build a <see cref="ManaCost"/> representing <paramref name="n"/>
    /// black mana pips. Returns <see cref="ManaCost.Zero"/> when
    /// <paramref name="n"/> is ≤ 0.
    /// </summary>
    internal static ManaCost BuildBlackMana(int n)
    {
        if (n <= 0) return ManaCost.Zero;
        return ManaCost.Parse(string.Concat(Enumerable.Repeat("{B}", n)));
    }
}

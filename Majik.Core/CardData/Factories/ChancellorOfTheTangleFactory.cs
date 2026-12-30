using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Chancellor of the Tangle (New Phyrexia,
/// {4}{G}{G}{G}).
///
/// Creature — Phyrexian Beast 6/7. Oracle text (Scryfall, verified):
///   "You may reveal this card from your opening hand. If you do, at the
///    beginning of your first main phase of the game, add {G}."
///   "Vigilance, reach"
///
/// ## Implemented
///
/// - 6/7 Creature — Phyrexian Beast, mana cost {4}{G}{G}{G} (MV 7, green).
///
/// - <b>Opening-hand reveal rider</b> (CR 103.6 / CR 603.7) — implemented
///   as the <see cref="KeywordAbility"/> marker
///   <c>"OpeningHandRevealAddMana:{G}"</c>.
///   The shared <see cref="OpeningHandRevealAddManaTrigger"/> subscriber
///   (wired by <see cref="GameDriver"/> at game start) prompts via
///   <see cref="Majik.Core.Players.Agents.IPlayerAgent.ChooseYesNoAsync"/>
///   on the <see cref="Majik.Core.Events.OpeningHandCheckEvent"/>; on yes
///   it registers a <see cref="DelayedTriggeredAbility"/> with the supplied
///   <see cref="TriggerManager"/> that fires once on the revealer's first
///   <see cref="Majik.Core.StateMachine.StepStateType.PreCombatMain"/>.
///   The delayed trigger adds {G} to the revealer's mana pool (CR 605.1a)
///   then auto-unregisters (CR 603.7d).
///
/// - <b>Vigilance (CR 702.20)</b> — <see cref="KeywordAbility"/> marker.
///   Combat-abilities subsystem reads the marker to prevent tapping when
///   the creature is declared as an attacker.
///
/// - <b>Reach (CR 702.17)</b> — <see cref="KeywordAbility"/> marker.
///   Lets Chancellor block creatures with flying.
///
/// ## Wiring
/// Single <see cref="Create(Player)"/> overload — no cast trigger, no
/// zone service wiring; the opening-hand effect is handled entirely by
/// the shared subscriber registered at game start by
/// <see cref="GameDriver"/>.
/// </summary>
[CardName("Chancellor of the Tangle")]
public static class ChancellorOfTheTangleFactory
{
    public const string CardName = "Chancellor of the Tangle";
    public const string PrintedManaCost = "{4}{G}{G}{G}";
    public const int Power = 6;
    public const int Toughness = 7;

    /// <summary>Construct Chancellor of the Tangle.</summary>
    /// <param name="owner">Card owner / initial controller.</param>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            supertypes: Array.Empty<CardSupertype>(),
            subtypes: new[] { CardSubtype.Phyrexian, CardSubtype.Beast });

        card.SetOwner(owner);
        card.SetController(owner);

        // CR 103.6b, 603.7 — reveal, then {G} at your first main phase of the game.
        card.AddAbility(new OpeningHandAbility(new OpeningHandActionDef(OpeningHandMoment.YourFirstMainPhase,
            new EffectDef.AddMana(ManaColor.Green, new QuantityDef.Fixed(1))), card));

        // ----------------------------------------------------------------
        // Vigilance (CR 702.20) — attacker does not tap.
        // Same marker shape as StandingTroopsFactory / KessDissidentMage.
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility("Vigilance", card, owner));

        // ----------------------------------------------------------------
        // Reach (CR 702.17) — can block flying creatures.
        // Same marker shape as HitchclawRecluseFactory / CanopySpider.
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility("Reach", card, owner));

        return card;
    }
}

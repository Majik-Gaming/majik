using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Blighted Agent (New Phyrexia, {1}{U}).
///
/// Creature — Phyrexian Human Rogue 1/1. Oracle text:
///   "Blighted Agent can't be blocked.
///    Infect (This creature deals damage to creatures in the form of
///    -1/-1 counters and to players in the form of poison counters.)"
///
/// ## Implemented (v1)
///
/// - 1/1 <see cref="Creature"/> at {1}{U} with subtypes Phyrexian,
///   Human, Rogue.
/// - <b>Can't be blocked (CR 509.1b)</b> — <see cref="CombatAbilities.Unblockable"/> is read through layer 6.
/// - <b>Infect (CR 702.90)</b> — wired as a <see cref="KeywordAbility"/>
///   marker. The combat-damage replacement (CR 702.90b — infect
///   sources deal damage to creatures as -1/-1 counters and to players
///   as poison counters) is not yet plumbed engine-side; the marker
///   surfaces the keyword on the card so a downstream Infect primitive
///   picks Blighted Agent up for free. Same posture as
///   <see cref="InkmothNexusFactory"/>'s Infect marker on the animated
///   land body.
///
/// ## Deferred (v1 gaps)
///
/// - <b>Infect damage-replacement</b>: the combat-damage pipeline
///   currently treats Infect-sourced damage as ordinary damage. Poison
///   counter tracking on <see cref="Player"/> and the layered combat
///   replacement land in a follow-up infrastructure PR. When that
///   lands, Blighted Agent + Phyrexian Crusader + Plague Myr +
///   Inkmoth Nexus all become live infect threats without further card
///   wiring.
/// </summary>
[CardName("Blighted Agent")]
public static class BlightedAgentFactory
{
    public const string CardName = "Blighted Agent";
    public const string PrintedManaCost = "{1}{U}";
    public const int Power = 1;
    public const int Toughness = 1;

    /// <summary>
    /// Construct Blighted Agent for the named card dispatcher.
    /// </summary>
    public static Creature Create(Player owner) => Create(owner, effects: null);

    /// <summary>
    /// Construct Blighted Agent with its intrinsic blocking restriction.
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
            subtypes: new[]
            {
                CardSubtype.Phyrexian,
                CardSubtype.Human,
                CardSubtype.Rogue,
            });

        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new KeywordAbility(CombatAbilities.Unblockable, card, owner));

        // ----------------------------------------------------------------
        // Infect — CR 702.90. Keyword marker only; the combat-damage
        // replacement (-1/-1 counters to creatures + poison counters to
        // players) is deferred. Marker exists so future Infect primitive
        // picks up Blighted Agent without re-touching the factory.
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility("Infect", card, owner));

        return card;
    }
}

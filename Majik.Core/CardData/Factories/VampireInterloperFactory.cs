using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Vampire Interloper (Innistrad, {1}{B}).
///
/// Creature — Vampire Scout 2/1. Oracle text (verified against Scryfall
/// 2026-06-02):
///   "Flying
///    This creature can't block."
///
/// A near-vanilla evasive beater that composes two analogue shapes already in
/// the engine:
/// - <b>Flying</b> (CR 702.9): <see cref="KeywordAbility"/> marker read by
///   <c>CombatAbilities.HasFlying</c> for evasion in the combat validator —
///   same wire-up shape as <see cref="FaerieSeerFactory"/>.
/// - <b>Can't block (CR 509.1b)</b> — <see cref="CombatAbilities.CantBlock"/> is read through layer 6.
///
/// The base card shape (name / Creature type / Vampire Scout subtypes /
/// {1}{B} cost / 2/1 body) is materialised from the embedded JSON definition
/// (<c>vampire-interloper.json</c>) via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>; the Flying keyword and the
/// can't-block rider are layered on here because the JSON
/// <c>AbilityDefinition</c> schema expresses neither yet (same posture as
/// <see cref="BloodsoakedChampionFactory"/> / <see cref="FaerieSeerFactory"/>).
///
/// ## Implemented (v1)
/// - <b>Creature shape</b> Vampire Scout 2/1 at printed cost {1}{B}.
///   Color identity black (derived from the {B} pip per CR 202.2c). Mana
///   value 2 (CR 202.3).
/// - <b>Flying</b> (CR 702.9): <see cref="KeywordAbility"/> marker.
/// - <b>Can't block (CR 509.1b)</b> — <see cref="CombatAbilities.CantBlock"/> is read through layer 6.
///
/// The named card dispatcher uses the single-argument factory.
/// </summary>
[CardName("Vampire Interloper")]
public static class VampireInterloperFactory
{
    public const string CardName = "Vampire Interloper";

    /// <summary>JSON slug for the embedded base-shape definition.</summary>
    public const string Slug = "vampire-interloper";

    public const int Power = 2;
    public const int Toughness = 1;

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource(Slug);

    /// <summary>
    /// Construct Vampire Interloper for the named card dispatcher.
    /// </summary>
    public static Creature Create(Player owner) => Create(owner, effects: null);

    /// <summary>
    /// Construct Vampire Interloper with its intrinsic blocking restriction.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="effects">The calling factory’s effects service.</param>
    public static Creature Create(Player owner, ContinuousEffectsService? effects)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Creature, Vampire
        // Scout subtypes, {1}{B}, 2/1). The JSON carries no abilities — Flying
        // and the can't-block rider are layered on below.
        var card = (Creature)CardDefinitionFactory.Build(Definition, owner);
        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // Flying (CR 702.9). Keyword marker — CombatAbilities.HasFlying
        // reads this for evasion in the combat validator. Same wire-up
        // shape as Faerie Seer.
        // ----------------------------------------------------------------
        card.AddAbility(new KeywordAbility("Flying", card, owner));

        card.AddAbility(new KeywordAbility(CombatAbilities.CantBlock, card, owner));

        return card;
    }
}

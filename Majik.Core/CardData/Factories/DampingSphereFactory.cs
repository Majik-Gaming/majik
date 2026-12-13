using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Damping Sphere (Dominaria — Artifact {2}).
///
/// Oracle text:
///   "If a land is tapped for two or more mana, it produces {C} instead
///    of any other type and amount."
///   "Each spell a player casts costs {1} more to cast for each other
///    spell that player has cast this turn."
///
/// ## Implementation
///
/// ### Rider 1 — land-mana cap (CR 605, CR 106.6).
/// Wired via <see cref="DampingSphereCappedManaAbility"/> which
/// <see cref="EffectiveManaAbilities.For(Permanent, ContinuousEffectsService?,
/// Player?, IEnumerable{Player}?)"/> applies whenever any battlefield
/// contains a card named Damping Sphere. The wrapper invokes the inner
/// mana ability (so the land still taps + any "Pay 1 life" / painland
/// side-effects still fire), then replaces the produced mana with a
/// single {C} whenever the total would be two or more. Symmetric — caps
/// the controller's own lands too. Only mana abilities sourced from a
/// <see cref="Land"/> are wrapped (Mox / Lotus Petal / Sol Ring etc.
/// pass through unchanged, matching the printed "land" qualifier).
///
/// Callers wiring a real game loop must thread the all-players list into
/// <see cref="EffectiveManaAbilities.For"/> for the cap to fire;
/// <see cref="Majik.Core.Costs.ManaPaymentResolver"/> is not yet
/// updated to plumb this through automatically — listed as a deferred
/// gap. Tests exercise the cap by calling
/// <see cref="EffectiveManaAbilities.For"/> directly with the player
/// list.
///
/// ### Rider 2 — per-spell cost increase (CR 601.2f).
/// The shared cost modifier, read from the printed line: {1} more for each
/// spell its caster has already cast this turn.
/// </summary>
[CardName("Damping Sphere")]
public static class DampingSphereFactory
{
    public const string CardName = "Damping Sphere";
    public const string Cost = "{2}";

    private static readonly CostModifierDef Tax = CostModifierFamily.ReadPrinted(2,
        "Each spell a player casts costs {1} more to cast for each other spell that player has cast this turn.");

    /// <summary>Damping Sphere with both printed riders.</summary>
    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Artifact(CardName, Cost);
        card.SetOwner(owner);
        card.SetController(owner);

        // Rider 1: read by EffectiveManaAbilities while the permanent has it.
        card.AddAbility(new DampingSphereLandAbility(card));

        // Rider 2 — the printed cost line.
        CostModifierFamily.Materialize(card, Tax);

        return card;
    }
}

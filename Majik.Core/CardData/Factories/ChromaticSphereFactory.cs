using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Chromatic Sphere (Mirrodin / Fifth Dawn et al.,
/// {1}).
///
/// Artifact. Oracle text:
///   "{1}, {T}, Sacrifice this artifact: Add one mana of any color.
///    Draw a card."
///
/// Functionally near-identical to <see cref="ChromaticStarFactory"/>
/// ("{T}, Sacrifice this artifact: Add one mana of any color"). The two
/// differences are:
///   1. The Sphere's activation cost includes {1} (the Star is free to
///      activate).
///   2. The Sphere draws a card as part of activating its ability, whereas
///      the Star draws on a leaves-the-battlefield trigger.
///
/// CR 605.1a excludes this ability from mana abilities. The card is refused
/// until its classification is corrected (#4695). The legacy factory uses
/// the off-stack activation path (CR 605.3b), which awaits draw replacements
/// when exercised in a test game.
///
/// ## Implemented (v1)
/// - Card identity (Artifact, mana cost {1}, owner / controller wiring).
/// - <b>{1}, {T}, Sacrifice this: Add one mana of any color. Draw a card</b>
///   — five <see cref="ManaAbility"/> instances (one per WUBRG), same modal
///   fan-out as <see cref="ChromaticStarFactory"/> / <see cref="LotusPetalFactory"/>.
///   Each uses the (source, controller, manaGenerated, canActivateCheck,
///   additionalCostPayer) overload:
///     - <see cref="ManaAbility"/> checks and pays the controller's {1}.
///       The callback sacrifices the artifact. The draw is for the activating player (CR 109.5, 605.3).
///
/// ## Deferred (v1 gaps)
/// - <b>Sacrifice payment side effects</b>: mirrors Chromatic Star / Lotus
///   Petal — the engine's generic <see cref="Majik.Core.Costs.AdditionalCost"/>
///   sacrifice path is a no-op stub today, so the activation closure performs
///   the zone move directly.
/// - <b>{1} auto-fixing</b>: activation requires {1} to already be in the
///   mana pool; the engine doesn't auto-tap other sources to feed the cost.
///   Same posture as the filter-land cycle and every other additional-mana-
///   cost activated ability (Mind Stone's draw cost, Springleaf Drum, …).
/// - <b>Single modal-colour mana ability</b>: "Add one mana of any color"
///   is bound as five separate <see cref="ManaAbility"/> instances — the
///   bot's source-picker selects the right colour at payment time. Same
///   posture as Chromatic Star / Lotus Petal / Mox Opal.
/// </summary>
[CardName("Chromatic Sphere")]
public static class ChromaticSphereFactory
{
    public const string CardName = "Chromatic Sphere";
    public const string PrintedManaCost = "{1}";

    /// <summary>
    /// Construct Chromatic Sphere owned and controlled by <paramref name="owner"/>.
    /// </summary>
    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var sphere = new Artifact(CardName, PrintedManaCost);
        Permanent abilitySource = sphere;
        sphere.SetOwner(owner);
        sphere.SetController(owner);

        // ----------------------------------------------------------------
        // {1}, {T}, Sacrifice this artifact: Add one mana of any color.
        // Draw a card.
        //
        // Five ManaAbility instances (one per WUBRG) — same fan-out as
        // Chromatic Star / Lotus Petal. Each is gated on:
        //   (1) Chromatic Sphere is untapped,
        //   (2) Chromatic Sphere is still on the battlefield, AND
        //   (3) the controller can pay {1} from their mana pool.
        // The ability pays the declared {1} (CR 601.2g-h cost payment);
        // the additionalCostPayer then sacrifices the sphere (CR 701.16). The
        // cantrip resolves with the mana ability (CR 605.3, no stack).
        // ----------------------------------------------------------------
        var oneGeneric = ManaCost.Parse("1");

        foreach (var color in new[] { "W", "U", "B", "R", "G" })
        {
            sphere.AddAbility(new ManaAbility(
                source: sphere,
                controller: owner,
                manaGenerated: ManaCost.Parse(color),
                canActivateCheck: ManaRead.Cost(() => !abilitySource.IsTapped && abilitySource.Zone == ZoneType.Battlefield),
                additionalCostPayer: ManaAbilityCosts.Declared(new ManaAbilityCost(Mana: oneGeneric),
                    _ => ManaAbilityCosts.SacrificeSource(abilitySource)))
            {
                CostSacrificesOrDiscards = true,
                CostSacrificesOnlyItsSource = true,
                DrawsAfterCosts = 1,
            });
        }

        return sphere;
    }
}

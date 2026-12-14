using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Dimir Signet (Ravnica "signet" mana-rock cycle).
///
/// Oracle text (verified against Scryfall):
/// <code>
/// Artifact {2}.
/// {1}, {T}: Add {U}{B}.
/// </code>
///
/// ## Why a programmatic factory (not a JSON definition)
/// The signet's mana ability carries a <b>{1} additional mana cost</b>
/// paid into the same activation as the {T} tap. The JSON
/// <c>ManaAbilityDefinition</c> schema only models <c>produces</c> (the
/// plain <c>{T}: Add &lt;X&gt;</c> shape) — it has no additional-cost
/// surface — so a JSON-backed thin wrapper cannot express the signet.
/// This factory therefore builds the card in code, mirroring
/// <see cref="FilterLandCycleFactory"/>'s proven additional-cost
/// <see cref="ManaAbility"/> pattern (the only other "pay {1}, {T}: add
/// coloured mana" family in the pool). The {2} artifact identity matches
/// <see cref="TalismanCycleFactory"/>.
///
/// ## Implemented
/// - Artifact identity ({2}, owner / controller wiring) + printed name.
/// - <b>{1}, {T}: Add {U}{B}</b> — a single <see cref="ManaAbility"/>
///   built via the additional-cost overload:
///     - <c>manaGenerated</c> = <c>{U}{B}</c> (one blue + one black pip,
///       produced <i>together</i> — not a modal "or", unlike the filter
///       lands). CR 605.1 — mana ability, never on the stack.
///     - <see cref="ManaAbility"/> checks and pays the declared {1} from
///       the controller's pool before tapping the Signet (CR 109.5, 605.3).
///
/// Net mana: pay {1}, add {U}{B} — a +1 mana gain plus colour fixing, the
/// signature signet curve.
///
/// ## Deferred (v1 gaps — same posture as the filter lands)
/// - Activation requires {1} already in the mana pool; the engine does
///   not auto-tap other sources to feed the signet cost (no look-ahead
///   mana planner). Identical to every other additional-mana-cost
///   activated/mana ability (filter lands, Mind Stone's draw cost, …).
/// </summary>
[CardName("Dimir Signet")]
public static class DimirSignetFactory
{
    /// <summary>Printed mana cost shared by the whole signet cycle.</summary>
    public const string PrintedManaCost = "{2}";

    /// <summary>
    /// Construct Dimir Signet owned and controlled by <paramref name="owner"/>.
    /// </summary>
    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var signet = new Artifact("Dimir Signet", PrintedManaCost);
        signet.SetOwner(owner);
        signet.SetController(owner);

        // {1}, {T}: Add {U}{B}. ManaAbility checks and pays the declared {1}.
        var output = ManaCost.Parse("UB");
        var oneGeneric = ManaCost.Parse("1");

        signet.AddAbility(new ManaAbility(
            source: signet,
            controller: owner,
            manaGenerated: output,
            canActivateCheck: null,
            additionalCostPayer: ManaAbilityCosts.PayMana(oneGeneric)));

        return signet;
    }
}

using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Nettlecyst (New Phyrexia, {3}).
///
/// Artifact — Equipment. Oracle text (Scryfall, verified 2026-05-29):
///   "Living weapon (When this Equipment enters, create a 0/0 black
///    Phyrexian Germ creature token, then attach this to it.)"
///   "Equipped creature gets +1/+1 for each artifact and/or enchantment
///    you control."
///   "Equip {2}"
///
/// Living weapon is bound from the printed text by <see cref="KeywordBinder"/> (Rule 702.92a).
///
/// - <b>Static "+1/+1 for each artifact and/or enchantment you control"</b>
///   — the dynamic-N <see cref="Majik.Core.Effects.PtEffects.AttachedBoost"/> overload (Layer 7c,
///   CR 613 Layer 7c). Both the power and toughness closures sample the
///   SAME count (artifacts + enchantments under the controller), so the
///   bonus is symmetric +N/+N, unlike Cranial Plating's +N/+0. The boost
///   reads <see cref="Permanent.AttachedTo"/> dynamically, so re-equipping
///   transfers it without re-registration; <see cref="Majik.Core.Effects.PtEffects.AttachedBoost"/>
///   gates on being on the battlefield AND attached.
/// - <b>Equip {2}</b> — activated ability (CR 702.6) via the shared
///   <see cref="EquipActivatedAbility"/> primitive, threading the
///   Puresteel-Paladin zero-equip cost-provider hook for parity with the
///   rest of the equipment cycle.
///
/// </summary>
[CardName("Nettlecyst")]
public static class NettlecystFactory
{
    public const string CardName = "Nettlecyst";
    public const string Cost = "{3}";
    public const string EquipCost = "{2}";

    /// <summary>Constructs the Equipment with its equip ability.</summary>
    public static Artifact Create(Player owner) => Create(owner, continuousEffects: null);

    /// <summary>Constructs the Equipment and registers its dynamic boost when supplied a game effects service.</summary>
    public static Artifact Create(Player owner, ContinuousEffectsService? continuousEffects)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Artifact(
            name: CardName,
            manaCost: Cost,
            subtypes: new[] { CardSubtype.Equipment });

        card.SetOwner(owner);
        card.SetController(owner);

        // --------------------------------------------------------------
        // Static "Equipped creature gets +1/+1 for each artifact and/or
        // enchantment you control." Dynamic-N AttachedBoostEffect samples
        // the controller's artifact+enchantment count at each layer pass
        // (CR 613 Layer 7c). Both stats read the SAME count → symmetric
        // +N/+N (contrast Cranial Plating's +N/+0).
        // --------------------------------------------------------------
        if (continuousEffects != null)
        {
            continuousEffects.Register(PtEffects.AttachedBoost(
                source: card,
                power: ArtifactsAndEnchantmentsYouControl,
                toughness: ArtifactsAndEnchantmentsYouControl));
        }

        // --------------------------------------------------------------
        // Equip {2} — standard equipment-cycle Equip activated ability
        // (CR 702.6) via the shared primitive. Threads the Puresteel
        // zero-cost provider hook.
        // --------------------------------------------------------------
        var equipAbility = new EquipActivatedAbility(
            source: card,
            cost: EquipCost);

        card.AddAbility(equipAbility);

        return card;
    }

    /// <summary>The count the effect applies, as it stands for <paramref name="equipment"/>.</summary>
    public static int CountArtifactsAndEnchantments(Permanent equipment) => ArtifactsAndEnchantmentsYouControl.In(equipment);

    /// <summary>"For each artifact and/or enchantment you control".</summary>
    /// <remarks>If phasing (CR 702.26) is added, this count must exclude phased-out permanents.</remarks>
    private static Quantity ArtifactsAndEnchantmentsYouControl =>
        Quantity.Count(Selector.Permanents((ObjectFilter.Is(CardType.Artifact) | ObjectFilter.Is(CardType.Enchantment)) & ObjectFilter.YouControl));
}

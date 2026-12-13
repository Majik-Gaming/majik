using System.Numerics;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.Rules;

/// <summary>
/// CR 207.2c — <b>Domain</b>. Domain abilities count the number of basic
/// land types among lands you control. The five basic land types
/// ({Plains, Island, Swamp, Mountain, Forest}) contribute; Wastes is a
/// basic LAND without a basic LAND TYPE (CR 305.6) so it doesn't count.
/// Non-basic lands that print basic land types — shocklands (Hallowed
/// Fountain = Plains + Island), original duals (Tropical Island = Forest
/// + Island), Triomes — contribute every basic type in their subtype
/// list. Fetchlands (Bloodstained Mire) have no basic land type and
/// contribute zero.
///
/// This is the canonical Domain counter used by all Domain-scaling cards
/// (Tribal Flames, Leyline Binding, Scion of Draco, and the rest of the
/// Domain / Coalition / WAR cycle). Cards that need cost reduction
/// scaled by domain should compose a
/// <see cref="Majik.Core.Definitions.CostAmount.BasicLandTypes"/>; cards
/// that need a resolve-time scalar (Tribal Flames, Coalition Honor Guard)
/// can call <see cref="CountTypes(Player, ContinuousEffectsService?)"/>
/// directly.
///
/// Layer-pipeline awareness: when a
/// <see cref="ContinuousEffectsService"/> is supplied the count uses
/// effective subtypes from the CR 613 layer pipeline (Blood Moon,
/// Spreading Seas, Urborg, Yavimaya feed through). Otherwise the current
/// characteristics are read through the permanent's own layer view.
/// </summary>
public static class Domain
{
    /// <summary>
    /// The five basic land subtypes that contribute to Domain
    /// (CR 207.2c / CR 205.3i / 305.6). Wastes is NOT a basic LAND TYPE
    /// — it's a basic land without a basic land type — so it's
    /// deliberately omitted.
    /// </summary>
    public static readonly IReadOnlySet<CardSubtype> BasicLandTypes = new HashSet<CardSubtype>
    {
        CardSubtype.Plains,
        CardSubtype.Island,
        CardSubtype.Swamp,
        CardSubtype.Mountain,
        CardSubtype.Forest,
    };

    /// <summary>
    /// CR 207.2c — count the distinct current basic land types among lands the controller controls.
    /// </summary>
    public static int CountTypes(Player controller) =>
        CountTypes(controller, effects: null);

    /// <summary>
    /// CR 207.2c — count distinct basic land types among lands the
    /// controller controls. When <paramref name="effects"/> is supplied
    /// the count uses effective subtypes from the CR 613 layer pipeline
    /// (Blood Moon retyping nonbasics to Mountain, for example).
    /// </summary>
    public static int CountTypes(Player controller, ContinuousEffectsService? effects)
    {
        ArgumentNullException.ThrowIfNull(controller);

        uint seen = 0;
        var battlefield = controller.Zones.Battlefield.CardsView;
        for (var i = 0; i < battlefield.Count; i++)
        {
            if (battlefield[i] is not Permanent land || !CurrentTypes.HasType(land, CardType.Land)) continue;

            var subtypes = effects is not null
                ? effects.EffectiveSubtypes(land)
                : CurrentTypes.Subtypes(land);

            foreach (var st in subtypes)
                seen |= st switch
                {
                    CardSubtype.Plains => 1u,
                    CardSubtype.Island => 2u,
                    CardSubtype.Swamp => 4u,
                    CardSubtype.Mountain => 8u,
                    CardSubtype.Forest => 16u,
                    _ => 0u,
                };
            if (seen == 0b11111u) return 5;
        }
        return BitOperations.PopCount(seen);
    }
}

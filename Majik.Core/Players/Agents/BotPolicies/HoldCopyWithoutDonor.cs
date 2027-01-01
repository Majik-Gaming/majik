using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Waits with a creature that has no toughness of its own until it can enter as a copy of something better
/// (CR 614.12, 704.5f). Altered Ego gets its counters only from the copy, so a larger X doesn't save it.</summary>
internal sealed class HoldCopyWithoutDonor() : CastHold(160, 60)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Alternative is not IFaceCastCost
        && cast.Card is Permanent { Definition.Faces: [var face, ..] } entrant
        && CopiesAsItEnters(face)
        && CurrentCharacteristics.IsCreature(entrant) && entrant.GetEffectiveToughness() <= 0
        && CopyActivationPolicy.ProjectEntry(entrant, cast.Self, castX: 0, cast.Alternative) is null;

    private static bool CopiesAsItEnters(FaceDef face)
    {
        for (var i = 0; i < face.Abilities.Count; i++)
            if (face.Abilities[i] is EntersAsCopyDef) return true;
        return false;
    }
}

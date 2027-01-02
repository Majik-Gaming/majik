using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>CR 303.4, 603.6: an Aura that returns its host during its controller's upkeep.</summary>
internal static class ReturnAuraTargets
{
    internal static EffectDef.ReturnToOwnersHand? Of(FaceDef face)
    {
        if (!face.Printed.Subtypes.Contains(CardSubtype.Aura)) return null;
        for (var i = 0; i < face.Abilities.Count; i++)
            if (face.Abilities[i] is TriggeredAbilityDef
                {
                    When: TriggerDef.YourStep { Step: StepStateType.Upkeep },
                    If: null,
                    Optional: false,
                    Effect: EffectDef.ReturnToOwnersHand { Who: Affected.AttachedHost, WithAuras: not null } returned,
                }) return returned;
        return null;
    }
}

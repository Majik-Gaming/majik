using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

internal static class DepartureAuraTargets
{
    internal static TargetPolarity? Of(FaceDef face)
    {
        foreach (var ability in face.Abilities)
        {
            if (ability is not TriggeredAbilityDef { When: TriggerDef.ObjectLeaves { Host: not null }, Effect: var effect })
                continue;
            if (effect is EffectDef.ReturnFromGraveyard
                { Who: Affected.ArrivedAfterDeparture, To: ReturnTo.Battlefield battlefield })
                return battlefield.UnderOwnersControl ? TargetPolarity.Beneficial : TargetPolarity.Harmful;
            if (effect is EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController }
                or EffectDef.LoseLife { Who: LifeLosers.ItsController or LifeLosers.ThatCreaturesController })
                return TargetPolarity.Harmful;
        }
        return null;
    }
}

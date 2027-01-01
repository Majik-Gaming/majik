using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

internal static class BlockWatchTargets
{
    internal static TargetPolarity? Of(FaceDef face)
    {
        foreach (var ability in face.Abilities)
        {
            if (ability is TriggeredAbilityDef
                {
                    When: TriggerDef.ObjectAttacks { Host.Attachment: Attachment.Enchanted },
                    Effect: EffectDef.DelayedObjectAction { Action: TokenFateAction.ReturnToHand },
                }) return TargetPolarity.Harmful;
            if (ability is not TriggeredAbilityDef { When: TriggerDef.BlockChange
                { Host.Attachment: Attachment.Enchanted }, Effect: var effect }) continue;
            if (effect is EffectDef.LoseLife { Who: LifeLosers.ItsController }
                or EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController or Affected.TriggeringPermanent })
                return TargetPolarity.Harmful;
            if (effect is EffectDef.GainLife { Who: null } or EffectDef.DelayedObjectAction
                { Action: TokenFateAction.Destroy, Subjects: [Affected.TriggeringPermanent { PrintedReference: "the other creature" }] })
                return TargetPolarity.Beneficial;
        }
        return null;
    }
}

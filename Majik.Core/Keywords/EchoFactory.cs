using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.Keywords;

/// <summary>Echo's upkeep condition (CR 702.30a) and its resolution payment (CR 118.12a).</summary>
internal static class EchoFactory
{
    internal static TriggeredAbilityDef Frame(CostDef.Mana price) =>
        new(new TriggerDef.YourStep(StepStateType.Upkeep),
            new EffectDef.MayPay(price, otherwise: new EffectDef.SacrificeSource(new Affected.ThisObject("it")),
                form: EffectDef.PaymentForm.Echo))
        {
            If = new ConditionDef.EchoAcquisition(),
        };
}

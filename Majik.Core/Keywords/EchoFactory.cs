using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;

namespace Majik.Core.Keywords;

/// <summary>Echo's upkeep condition (CR 702.30a) and its resolution payment (CR 118.12a).</summary>
public static class EchoFactory
{
    /// <summary>Build the typed echo frame for callers which still build their own cards.</summary>
    public static TriggeredAbility Build(Permanent source, ManaCost echoCost)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(echoCost);
        var controller = source.Controller ?? source.Owner
            ?? throw new InvalidOperationException("Echo source must have a controller or owner.");
        return Frame(new CostDef.Mana(echoCost.ToBraceString())).Build(source, controller);
    }

    internal static TriggeredAbilityDef Frame(CostDef.Mana price) =>
        new(new TriggerDef.YourStep(StepStateType.Upkeep),
            new EffectDef.MayPay(price, otherwise: new EffectDef.SacrificeSource(new Affected.ThisObject("it")),
                form: EffectDef.PaymentForm.Echo))
        {
            If = new ConditionDef.EchoAcquisition(),
        };
}

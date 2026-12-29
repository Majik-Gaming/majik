using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefMayPayCase : RecordCase<EffectDef.MayPay>
{
    protected override EffectDef.MayPay Make() =>
        new(new CostDef.Mana("{1}"), new EffectDef.Draw(QuantityDef.Of(1)));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.MayPay(new CostDef.Mana("{2}"), new EffectDef.Draw(QuantityDef.Of(1))),
        new EffectDef.MayPay(new CostDef.Mana("{1}"), new EffectDef.Draw(QuantityDef.Of(2))),
        new EffectDef.MayPay(new CostDef.Mana("{1}"), otherwise: new EffectDef.SacrificeSource(new Affected.ThisObject("it")),
            form: EffectDef.PaymentForm.Unless),
    ];
}

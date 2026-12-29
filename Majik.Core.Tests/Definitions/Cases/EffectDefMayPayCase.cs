using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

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
        new EffectDef.MayPay(new CostDef.SacrificeSelf("it"), new EffectDef.Draw(QuantityDef.Of(3))),
        new EffectDef.MayPay(new CostDef.Sacrifice(ObjectFilter.Is(CardType.Creature), 0,
            "any number of creatures with total power 12 or greater", new ObjectCostGroup(MinimumTotalPower: 12, Range: new())),
            otherwise: new EffectDef.SacrificeSource(new Affected.ThisObject("it")), form: EffectDef.PaymentForm.Unless),
    ];
}

using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefIfYouDoCase : RecordCase<EffectDef.IfYouDo>
{
    protected override EffectDef.IfYouDo Make() =>
        new(new EffectDef.Exile(new Affected.ThisObject("it")), new EffectDef.GainLife(new QuantityDef.Fixed(4)));
}

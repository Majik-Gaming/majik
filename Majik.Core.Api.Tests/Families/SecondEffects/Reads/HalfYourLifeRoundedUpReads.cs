using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class HalfYourLifeRoundedUpReads : SecondEffectRead<QuantityDef.HalfYourLifeRoundedUp>
{
    internal override ReadFlow Read(QuantityDef.HalfYourLifeRoundedUp node, ref ReadContext read)
    {
        read.Add("operand/controller life", "Controller", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}

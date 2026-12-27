using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class RevealedTopMaxManaValueReads : SecondEffectRead<QuantityDef.RevealedTopMaxManaValue>
{
    internal override ReadFlow Read(QuantityDef.RevealedTopMaxManaValue node, ref ReadContext read)
    {
        read.Add("operand/revealed top maximum", "other faces", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}

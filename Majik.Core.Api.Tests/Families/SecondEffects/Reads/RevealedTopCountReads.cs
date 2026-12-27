using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class RevealedTopCountReads : SecondEffectRead<QuantityDef.RevealedTopCount>
{
    internal override ReadFlow Read(QuantityDef.RevealedTopCount node, ref ReadContext read)
    {
        read.Add("operand/revealed top count", "draw replacement", ReadTime.Resolve);
        read.Add("operand/revealed top count", "departed player", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}


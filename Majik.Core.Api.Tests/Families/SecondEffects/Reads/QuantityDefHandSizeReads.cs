using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityDefHandSizeReads : SecondEffectRead<QuantityDef.HandSize>
{
    internal override ReadFlow Read(QuantityDef.HandSize node, ref ReadContext read)
    {
        read.ExcludePlayerOnly();
        return ReadFlow.Stop;
    }
}

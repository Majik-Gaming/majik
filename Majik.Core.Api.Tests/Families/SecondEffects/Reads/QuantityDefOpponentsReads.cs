using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityDefOpponentsReads : SecondEffectRead<QuantityDef.Opponents>
{
    internal override ReadFlow Read(QuantityDef.Opponents node, ref ReadContext read)
    {
        read.ExcludePlayerOnly();
        return ReadFlow.Stop;
    }
}

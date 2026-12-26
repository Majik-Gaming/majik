using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityDefCountOfReads : SecondEffectRead<QuantityDef.CountOf>
{
    internal override ReadFlow Read(QuantityDef.CountOf node, ref ReadContext read)
    {
        read.Role = "operand/count";
        return ReadFlow.Children;
    }
}

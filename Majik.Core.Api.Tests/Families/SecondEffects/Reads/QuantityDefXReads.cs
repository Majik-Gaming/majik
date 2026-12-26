using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class QuantityDefXReads : SecondEffectRead<QuantityDef.X>
{
    internal override ReadFlow Read(QuantityDef.X node, ref ReadContext read)
    {
        // CR 107.3b, 707.10: X is 0 when the spell is cast without paying, and a copy keeps the original's.
        read.Add("operand/announced X", "copy", read.Time);
        return ReadFlow.Stop;
    }
}

using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostDefDiscardReads : SecondEffectRead<CostDef.Discard>
{
    internal override ReadFlow Read(CostDef.Discard node, ref ReadContext read)
    {
        if (node.Filter is { } filter && ReadContext.ReadsCharacteristics(filter))
        {
            read.Add("resource/Discard", "other faces", ReadTime.Pay);
            return ReadFlow.Stop;
        }

        read.ExcludeOffBattlefield();
        return ReadFlow.Stop;
    }
}

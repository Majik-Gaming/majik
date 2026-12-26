using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class TimingDefReads : SecondEffectRead<TimingDef>
{
    internal override ReadFlow Read(TimingDef node, ref ReadContext read)
    {
        if (node.If is null)
        {
            read.Exclude("CR 602.5b, 602.5d, 307.1 (fixed activation window and limit)");
            return ReadFlow.Stop;
        }

        read.Role = "operand/activation";
        read.Time = ReadTime.Offer;
        return ReadFlow.Children;
    }
}

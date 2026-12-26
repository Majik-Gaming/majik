using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ContinuousEffectDefReads : SecondEffectRead<ContinuousEffectDef>
{
    internal override ReadFlow Read(ContinuousEffectDef node, ref ReadContext read)
    {
        read.Role = "operand/static selector";
        read.Time = ReadTime.Layers;
        return ReadFlow.Children;
    }
}

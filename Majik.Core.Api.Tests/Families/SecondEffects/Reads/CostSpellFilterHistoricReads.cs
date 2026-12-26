using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterHistoricReads : SecondEffectRead<CostSpellFilter.Historic>
{
    internal override ReadFlow Read(CostSpellFilter.Historic node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        read.Uncovered(read.Role + "/" + read.RecordName);
        return ReadFlow.Children;
    }
}

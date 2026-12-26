using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterAnyReads : SecondEffectRead<CostSpellFilter.Any>
{
    internal override ReadFlow Read(CostSpellFilter.Any node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        read.Uncovered(read.Role + "/" + read.RecordName);
        return ReadFlow.Children;
    }
}

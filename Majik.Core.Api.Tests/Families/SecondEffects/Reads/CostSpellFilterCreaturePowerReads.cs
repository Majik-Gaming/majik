using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterCreaturePowerReads : SecondEffectRead<CostSpellFilter.CreaturePower>
{
    internal override ReadFlow Read(CostSpellFilter.CreaturePower node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        read.Uncovered(read.Role + "/" + read.RecordName);
        return ReadFlow.Children;
    }
}

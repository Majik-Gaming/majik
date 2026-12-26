using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterCreatureOfChosenTypeReads : SecondEffectRead<CostSpellFilter.CreatureOfChosenType>
{
    internal override ReadFlow Read(CostSpellFilter.CreatureOfChosenType node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        read.Uncovered(read.Role + "/" + read.RecordName);
        return ReadFlow.Children;
    }
}

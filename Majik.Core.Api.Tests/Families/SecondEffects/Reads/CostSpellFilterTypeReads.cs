using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterTypeReads : SecondEffectRead<CostSpellFilter.Type>
{
    internal override ReadFlow Read(CostSpellFilter.Type node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        read.Add(read.Role + "/" + read.RecordName, "Types", read.Time);
        return ReadFlow.Children;
    }
}

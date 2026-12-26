using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterSubtypeReads : SecondEffectRead<CostSpellFilter.Subtype>
{
    internal override ReadFlow Read(CostSpellFilter.Subtype node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        read.Add(read.Role + "/" + read.RecordName, "Subtypes", read.Time);
        return ReadFlow.Children;
    }
}

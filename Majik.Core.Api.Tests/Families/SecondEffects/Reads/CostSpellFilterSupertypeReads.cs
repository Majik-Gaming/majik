using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterSupertypeReads : SecondEffectRead<CostSpellFilter.Supertype>
{
    internal override ReadFlow Read(CostSpellFilter.Supertype node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        read.Add(read.Role + "/" + read.RecordName, "Supertypes", read.Time);
        return ReadFlow.Children;
    }
}

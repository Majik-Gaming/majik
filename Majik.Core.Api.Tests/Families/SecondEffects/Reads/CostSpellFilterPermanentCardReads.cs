using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterPermanentCardReads : SecondEffectRead<CostSpellFilter.PermanentCard>
{
    internal override ReadFlow Read(CostSpellFilter.PermanentCard node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        read.Add(read.Role + "/" + read.RecordName, "Types", read.Time);
        return ReadFlow.Children;
    }
}

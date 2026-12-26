using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterMonocoloredReads : SecondEffectRead<CostSpellFilter.Monocolored>
{
    internal override ReadFlow Read(CostSpellFilter.Monocolored node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        read.Add(read.Role + "/" + read.RecordName, "Colors", read.Time);
        return ReadFlow.Children;
    }
}

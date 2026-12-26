using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterMulticoloredReads : SecondEffectRead<CostSpellFilter.Multicolored>
{
    internal override ReadFlow Read(CostSpellFilter.Multicolored node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        read.Add(read.Role + "/" + read.RecordName, "Colors", read.Time);
        return ReadFlow.Children;
    }
}

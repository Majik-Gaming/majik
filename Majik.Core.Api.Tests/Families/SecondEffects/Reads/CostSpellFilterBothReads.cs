using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterBothReads : SecondEffectRead<CostSpellFilter.Both>
{
    internal override ReadFlow Read(CostSpellFilter.Both node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        return ReadFlow.Children;
    }
}

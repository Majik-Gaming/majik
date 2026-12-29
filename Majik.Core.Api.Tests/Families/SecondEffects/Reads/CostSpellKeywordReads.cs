using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CostSpellKeywordReads : SecondEffectRead<CostSpellFilter.Keyword>
{
    internal override ReadFlow Read(CostSpellFilter.Keyword node, ref ReadContext read)
    {
        if (!read.AddChosenFace()) read.AddCharacteristics(node.Required);
        return ReadFlow.Stop;
    }
}

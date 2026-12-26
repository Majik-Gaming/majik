using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterExceptReads : SecondEffectRead<CostSpellFilter.Except>
{
    internal override ReadFlow Read(CostSpellFilter.Except node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        read.Role += "/negated";
        return ReadFlow.Children;
    }
}

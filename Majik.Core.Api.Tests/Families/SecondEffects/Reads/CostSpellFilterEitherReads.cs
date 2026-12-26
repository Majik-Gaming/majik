using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostSpellFilterEitherReads : SecondEffectRead<CostSpellFilter.Either>
{
    internal override ReadFlow Read(CostSpellFilter.Either node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Children;
        return ReadFlow.Children;
    }
}

using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class SourceSelectorReads : SecondEffectRead<SourceSelector>
{
    internal override ReadFlow Read(SourceSelector node, ref ReadContext read)
    {
        read.Role = "source/selector";
        return ReadFlow.Children;
    }
}

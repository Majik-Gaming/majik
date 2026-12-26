using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class AttachedToSelectorReads : SecondEffectRead<AttachedToSelector>
{
    internal override ReadFlow Read(AttachedToSelector node, ref ReadContext read)
    {
        read.Role = "operand/attachment";
        return ReadFlow.Children;
    }
}

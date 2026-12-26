using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterYouControlSeveralReads : SecondEffectRead<ObjectFilter.YouControlSeveral>
{
    internal override ReadFlow Read(ObjectFilter.YouControlSeveral node, ref ReadContext read)
    {
        read.Role = "operand/condition";
        read.Add(read.Role, "Controller", read.Time);
        return ReadFlow.Children;
    }
}

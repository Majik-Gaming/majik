using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterYouControlOneReads : SecondEffectRead<ObjectFilter.YouControlOne>
{
    internal override ReadFlow Read(ObjectFilter.YouControlOne node, ref ReadContext read)
    {
        read.Role = "operand/condition";
        read.Add(read.Role, "Controller", read.Time);
        return ReadFlow.Children;
    }
}

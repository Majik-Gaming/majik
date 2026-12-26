using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterAnyOnTheBattlefieldReads : SecondEffectRead<ObjectFilter.AnyOnTheBattlefield>
{
    internal override ReadFlow Read(ObjectFilter.AnyOnTheBattlefield node, ref ReadContext read)
    {
        read.Role = "operand/condition";
        return ReadFlow.Children;
    }
}

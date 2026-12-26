using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterIsSuspectedReads : SecondEffectRead<ObjectFilter.IsSuspected>
{
    internal override ReadFlow Read(ObjectFilter.IsSuspected node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

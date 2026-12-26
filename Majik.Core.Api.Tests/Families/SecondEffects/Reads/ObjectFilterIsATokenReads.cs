using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterIsATokenReads : SecondEffectRead<ObjectFilter.IsAToken>
{
    internal override ReadFlow Read(ObjectFilter.IsAToken node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

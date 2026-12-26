using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterSharesTypeWithHostReads : SecondEffectRead<ObjectFilter.SharesTypeWithHost>
{
    internal override ReadFlow Read(ObjectFilter.SharesTypeWithHost node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

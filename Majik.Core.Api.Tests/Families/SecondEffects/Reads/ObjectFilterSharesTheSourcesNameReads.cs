using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterSharesTheSourcesNameReads : SecondEffectRead<ObjectFilter.SharesTheSourcesName>
{
    internal override ReadFlow Read(ObjectFilter.SharesTheSourcesName node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

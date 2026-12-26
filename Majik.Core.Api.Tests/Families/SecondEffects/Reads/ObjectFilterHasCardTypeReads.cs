using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterHasCardTypeReads : SecondEffectRead<ObjectFilter.HasCardType>
{
    internal override ReadFlow Read(ObjectFilter.HasCardType node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

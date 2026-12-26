using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterYouAreAtMaxSpeedReads : SecondEffectRead<ObjectFilter.YouAreAtMaxSpeed>
{
    internal override ReadFlow Read(ObjectFilter.YouAreAtMaxSpeed node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterIsAttachedToTheSourceReads : SecondEffectRead<ObjectFilter.IsAttachedToTheSource>
{
    internal override ReadFlow Read(ObjectFilter.IsAttachedToTheSource node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

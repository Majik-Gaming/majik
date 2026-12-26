using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterWithKeywordReads : SecondEffectRead<ObjectFilter.WithKeyword>
{
    internal override ReadFlow Read(ObjectFilter.WithKeyword node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

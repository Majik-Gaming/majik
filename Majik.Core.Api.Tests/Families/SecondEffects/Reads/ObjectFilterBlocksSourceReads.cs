using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterBlocksSourceReads : SecondEffectRead<ObjectFilter.BlocksSource>
{
    internal override ReadFlow Read(ObjectFilter.BlocksSource node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

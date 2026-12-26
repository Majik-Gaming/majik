using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterNonlandEntriesForYouReads : SecondEffectRead<ObjectFilter.NonlandEntriesForYou>
{
    internal override ReadFlow Read(ObjectFilter.NonlandEntriesForYou node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

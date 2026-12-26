using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterHasChosenCreatureTypeReads : SecondEffectRead<ObjectFilter.HasChosenCreatureType>
{
    internal override ReadFlow Read(ObjectFilter.HasChosenCreatureType node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

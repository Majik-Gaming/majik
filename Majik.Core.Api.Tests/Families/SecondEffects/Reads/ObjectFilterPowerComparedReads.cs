using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterPowerComparedReads : SecondEffectRead<ObjectFilter.PowerCompared>
{
    internal override ReadFlow Read(ObjectFilter.PowerCompared node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

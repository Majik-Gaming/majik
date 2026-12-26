using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterIsCommanderReads : SecondEffectRead<ObjectFilter.IsCommander>
{
    internal override ReadFlow Read(ObjectFilter.IsCommander node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

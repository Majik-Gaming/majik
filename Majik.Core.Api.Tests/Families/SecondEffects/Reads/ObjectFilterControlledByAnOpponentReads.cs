using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterControlledByAnOpponentReads : SecondEffectRead<ObjectFilter.ControlledByAnOpponent>
{
    internal override ReadFlow Read(ObjectFilter.ControlledByAnOpponent node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

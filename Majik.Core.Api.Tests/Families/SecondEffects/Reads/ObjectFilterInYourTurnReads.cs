using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterInYourTurnReads : SecondEffectRead<ObjectFilter.InYourTurn>
{
    internal override ReadFlow Read(ObjectFilter.InYourTurn node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

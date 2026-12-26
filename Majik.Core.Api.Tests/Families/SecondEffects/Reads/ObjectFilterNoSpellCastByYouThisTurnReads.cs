using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterNoSpellCastByYouThisTurnReads : SecondEffectRead<ObjectFilter.NoSpellCastByYouThisTurn>
{
    internal override ReadFlow Read(ObjectFilter.NoSpellCastByYouThisTurn node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

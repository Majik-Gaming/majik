using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterCardManaValueReads : SecondEffectRead<ObjectFilter.CardManaValue>
{
    internal override ReadFlow Read(ObjectFilter.CardManaValue node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

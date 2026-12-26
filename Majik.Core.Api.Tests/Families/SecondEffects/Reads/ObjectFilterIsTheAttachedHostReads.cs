using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterIsTheAttachedHostReads : SecondEffectRead<ObjectFilter.IsTheAttachedHost>
{
    internal override ReadFlow Read(ObjectFilter.IsTheAttachedHost node, ref ReadContext read) =>
        read.AddCharacteristics(node);
}

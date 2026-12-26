using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ObjectFilterExiledWithItReads : SecondEffectRead<ObjectFilter.ExiledWithIt>
{
    internal override ReadFlow Read(ObjectFilter.ExiledWithIt node, ref ReadContext read)
    {
        read.Add("operand/link", "zone identity", read.Time);
        read.ExcludeOffBattlefield();
        return ReadFlow.Stop;
    }
}

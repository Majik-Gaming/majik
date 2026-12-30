using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ExiledFromHandThisWayReads : SecondEffectRead<QuantityDef.ExiledFromHandThisWay>
{
    internal override ReadFlow Read(QuantityDef.ExiledFromHandThisWay node, ref ReadContext read)
    {
        read.Add("amount/cards actually exiled from the hand", "zone replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}

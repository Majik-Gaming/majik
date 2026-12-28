using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class GraveyardArrivalReads : SecondEffectRead<ObjectFilter.GraveyardArrival>
{
    internal override ReadFlow Read(ObjectFilter.GraveyardArrival node, ref ReadContext read)
    {
        read.Add("operand/graveyard arrival", "zone identity", read.Time);
        return ReadFlow.Children;
    }
}

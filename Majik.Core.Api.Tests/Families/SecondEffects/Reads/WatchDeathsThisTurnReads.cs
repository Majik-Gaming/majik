using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class WatchDeathsThisTurnReads : SecondEffectRead<WatchDeathsThisTurn>
{
    internal override ReadFlow Read(WatchDeathsThisTurn node, ref ReadContext read)
    {
        read.Add("operand/watched death", "object incarnation", ReadTime.Event);
        return ReadFlow.Children;
    }
}

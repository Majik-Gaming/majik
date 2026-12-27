using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class StandingZonePlayDefReads : SecondEffectRead<StandingZonePlayDef>
{
    internal override ReadFlow Read(StandingZonePlayDef node, ref ReadContext read)
    {
        read.Add("source/standing zone permission", "Controller", ReadTime.Offer);
        read.Add("operand/standing zone permission", "chosen face", ReadTime.Offer);
        if (node.While == StandingZoneCondition.Coven)
            read.Add("condition/coven", "Power", ReadTime.Offer);
        if (node.While == StandingZoneCondition.AttachedToCreature)
            read.Add("condition/attachment", "Types", ReadTime.Offer);
        if (node.While == StandingZoneCondition.OpponentControlsMoreLands)
            read.Add("condition/land counts", "Controller", ReadTime.Offer);
        return ReadFlow.Stop;
    }
}

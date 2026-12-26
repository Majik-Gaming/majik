using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostZoneAmountReads : SecondEffectRead<CostZoneAmount>
{
    internal override ReadFlow Read(CostZoneAmount node, ref ReadContext read)
    {
        if (node.Zone != ZoneType.Battlefield)
        {
            if (node.Filter is not null || node.Measure != CostZoneMeasure.Count)
            {
                read.Add("resource/cost " + node.Measure, "other faces", ReadTime.Pay);
                return ReadFlow.Stop;
            }

            read.ExcludeOffBattlefield();
            return ReadFlow.Stop;
        }

        if (node is { Scope: CostZoneScope.Opponents, Filter: null })
        {
            read.ExcludePlayerOnly();
            return ReadFlow.Stop;
        }

        read.Role = "resource/cost " + node.Measure;
        read.Time = ReadTime.Pay;
        read.Add(read.Role, "copy", read.Time);
        if (node.Scope != CostZoneScope.All) read.Add(read.Role, "Controller", read.Time);
        if (node.Measure == CostZoneMeasure.ManaValue) read.Add(read.Role, "ManaCost", read.Time);
        if (node.Measure == CostZoneMeasure.Power || node.MinimumPower is not null) read.Add(read.Role, "Power", read.Time);
        return ReadFlow.Children;
    }
}

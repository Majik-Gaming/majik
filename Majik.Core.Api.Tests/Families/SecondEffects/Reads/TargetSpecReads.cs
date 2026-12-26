using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class TargetSpecReads : SecondEffectRead<TargetSpec>
{
    internal override ReadFlow Read(TargetSpec node, ref ReadContext read)
    {
        var targetRole = read.Reader == "triggered" && node.Filter is ZoneSelector { Zone: ZoneType.Battlefield }
            ? TriggerTargetRole(node)
            : "target";
        if (node.Filter is ZoneSelector { Zone: ZoneType.Battlefield })
            read.Add(targetRole, "zone identity", ReadTime.Resolve);
        if (node.Rules.ControlledByRequest is not null)
        {
            read.Add("target/earlier target's controller", "Controller", ReadTime.Offer);
            read.Add("target/earlier target's controller", "Controller", ReadTime.Resolve);
        }
        if (node.Rules.DistinctFromRequest is not null)
            read.Add("target/earlier target", "zone identity", ReadTime.Offer);
        var firstFilterRead = read.Slots.Count;
        read.Visit(node.Filter, nameof(TargetSpec.Filter), "target", ReadTime.Offer);
        read.Visit(node.Filter, nameof(TargetSpec.Filter), "target", ReadTime.Resolve);
        if (targetRole != "target")
        {
            // Split the typed card-type reads as well as identity. Other properties keep their own keys.
            for (var i = firstFilterRead; i < read.Slots.Count; i++)
            {
                var filterRead = read.Slots[i];
                if (filterRead.Key.Role == "target/HasCardType")
                    read.Slots[i] = filterRead with { Key = filterRead.Key with { Role = targetRole + "/HasCardType" } };
            }
        }
        if (node.MaximumQuantity is { } ceiling)
            read.Visit(ceiling, nameof(TargetSpec.MaximumQuantity), "target ceiling", ReadTime.Offer);
        return ReadFlow.Stop;
    }

    // CR 115.1d, 115.3, 603.3d, 608.2b: the source exclusion, optional number, and partial resolution
    // of a group need evidence beyond a required single target.
    private static string TriggerTargetRole(TargetSpec target)
    {
        var role = target.Rules.NotItsSource ? "target/another" : "target";
        if (target.Min == 0) role += target.Max > 1 ? "/up to several" : "/up to one";
        else if (target.Max > target.Min) role += "/one or several";
        else if (target.Max > 1) role += "/required group";
        return role;
    }
}

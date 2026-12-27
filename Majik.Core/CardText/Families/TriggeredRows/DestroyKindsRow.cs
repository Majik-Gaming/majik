using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Destroy all [types]" (CR 701.8, 603.10a). The filter selects one group for a simultaneous move.</summary>
internal sealed class DestroyKindsRow : TriggerInstructionRow
{
    internal override string Id => "destroy-kinds";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Destroy { Who: Affected.Each };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Destroy
    {
        CantBeRegenerated: false,
        Who: Affected.Each { Distributive: false, ManaValue: null, Filter: ZoneSelector { Filter: var filter } } group,
    } && OfKinds(filter) && AffectedGroupFamily.PrintInstructionGroup(group) is not null;

    private static bool OfKinds(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType => true,
        ObjectFilter.Or(var first, var second) => OfKinds(first) && OfKinds(second),
        _ => false,
    };

    internal override bool Joins(EffectDef effect) => false;
}

using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 702.178. The printed object has the child ability only at max speed.</summary>
public sealed record MaxSpeedDef(FrameDef Ability) : FrameDef
{
    internal override IEnumerable<LinkDef> Reads => Ability.Reads;

    internal override IEnumerable<AbilityDef.Static> EntryStatics =>
        [EntryStaticAbilities.Conditional(ObjectFilter.YouHaveMaxSpeed,
            new Seq<AbilityDef>(Ability.EntryStatics.Prepend<AbilityDef>(Ability)))];

    internal override void Materialize(FrameBuildContext context) =>
        context.Under(Keywords.SpeedRules.Condition, () => Ability.Materialize(context));
}

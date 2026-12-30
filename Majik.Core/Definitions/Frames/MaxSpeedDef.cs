using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 702.178. The printed object has the child ability only at max speed.</summary>
public sealed record MaxSpeedDef(Seq<AbilityDef> Abilities) : FrameDef
{
    public MaxSpeedDef(FrameDef ability) : this(Seq.Of<AbilityDef>(ability)) { }

    internal override IEnumerable<LinkDef> Reads => Abilities.OfType<FrameDef>().SelectMany(frame => frame.Reads);

    internal override IEnumerable<AbilityDef.Static> EntryStatics =>
        [EntryStaticAbilities.Conditional(ObjectFilter.YouHaveMaxSpeed, Abilities)];

    internal override void Materialize(FrameBuildContext context) =>
        context.Under(Keywords.SpeedRules.Condition, () =>
        {
            if (context.Face is { } face)
                DefinitionBuild.MaterializeEach(face.Definition, face.Printed, Abilities, context, context.Owner, markers: true);
            else
                foreach (var frame in Abilities.Cast<FrameDef>()) frame.Materialize(context);
        });
}

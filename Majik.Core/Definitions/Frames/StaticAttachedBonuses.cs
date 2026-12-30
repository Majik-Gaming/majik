using Majik.Core.Layers;

namespace Majik.Core.Definitions;

/// <summary>CR 604.1, 611.3a, 613.6. One printed attachment ability with independent additions or opposite arms.</summary>
internal sealed record StaticAttachedBonuses(Seq<AbilityDef.Static> Bonuses) : FrameDef
{
    internal override IEnumerable<AbilityDef.Static> EntryStatics => Bonuses;

    internal override void Materialize(FrameBuildContext context) => context.AddAttachedBonuses(this);
}

using Majik.Core.Layers;

namespace Majik.Core.Definitions;

/// <summary>CR 604.1, 611.3a, 613.6. One static ability with different bonuses for its source and a group.</summary>
internal sealed record StaticBonusPair(AbilityDef.Static SourceBonus, AbilityDef.Static GroupBonus) : FrameDef
{
    internal override IEnumerable<AbilityDef.Static> EntryStatics => [SourceBonus, GroupBonus];

    internal override void Materialize(FrameBuildContext context) => context.AddStaticPair(this);
}

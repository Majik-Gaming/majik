using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="EffectDef.PlayExiledCard"/> (#5662).</summary>
internal sealed class EffectDefPlayExiledCardCase : RecordCase<EffectDef.PlayExiledCard>
{
    protected override EffectDef.PlayExiledCard Make() => new EffectDef.PlayExiledCard(new ConditionDef.YouAttackedWithAtLeast(3));

    internal override IEnumerable<object> Different() =>
        [
            new EffectDef.PlayExiledCard(new ConditionDef.YouAttackedWithAtLeast(2)),
            new EffectDef.PlayExiledCard(),
            Make() with { AtMostOne = true },
        ];
}

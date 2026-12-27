using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EachPlayerExilesCase : RecordCase<EffectDef.EachPlayerExiles>
{
    protected override EffectDef.EachPlayerExiles Make() => new(ZoneCardChoosers.EachOpponent, ZoneType.Graveyard);

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.EachPlayerExiles(ZoneCardChoosers.EachPlayer, ZoneType.Graveyard),
        new EffectDef.EachPlayerExiles(ZoneCardChoosers.EachOpponent, ZoneType.Hand),
        Make() with { Optional = true },
        Make() with { ForLinked = true },
    ];
}

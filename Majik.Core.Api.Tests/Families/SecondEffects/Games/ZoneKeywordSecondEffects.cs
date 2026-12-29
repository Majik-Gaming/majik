using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ZoneKeywordSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("zone-keyword", "source/zone keyword", "zone identity", ReadTime.Offer),
            "Anointer Priest", "family:embalm({3}{W})", "ability[0]",
            new ZoneKeywordDef(new AbilityDef.Keyword("Embalm"), "{3}{W}"),
            typeof(ZoneKeywordLinesInAGameTests),
            nameof(ZoneKeywordLinesInAGameTests.EmbalmStopsBeingOfferedWhenTheCardIsExiled),
            [], ["Rest in Peace"]),
    ];
}

using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CastMarkerCounterSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("triggered", "source/named counter placement", "counter replacement", ReadTime.Resolve),
            FiremindsResearchInAGameTests.Research,
            "family:triggered(marker-counter;Whenever you cast an instant or sorcery spell^ put a charge counter on ~.)",
            "ability[0].Effect", new EffectDef.PutCounters(new Affected.ThisObject("this enchantment"), CounterType.Charge, 1),
            typeof(FiremindsResearchInAGameTests), nameof(FiremindsResearchInAGameTests.DoubledPlacementsPayForTheDrawAndTheTargetedDamage),
            [2], [FiremindsResearchInAGameTests.Doubler]),
    ];
}

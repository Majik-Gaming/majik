using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.Keywords;

/// <summary>CR 702.87a. The printed price pays for a level counter at sorcery speed.</summary>
internal static class LevelUp
{
    internal const string Keyword = "Level up";

    internal static ActivatedAbilityDef Frame(string cost) => new(
        Seq.Of<CostDef>(new CostDef.Mana(cost)), default,
        new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.Level, 1), TimingDef.Sorcery);

    internal static string? CostOf(AbilityDef ability) =>
        ability is ActivatedAbilityDef { Costs: [CostDef.Mana mana], Effect: EffectDef.PutCounters counters }
        && counters.Counter == CounterType.Level && ability == Frame(mana.Cost) ? mana.Cost : null;
}

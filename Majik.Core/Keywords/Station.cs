using Majik.Core.Layers;
using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 702.184a. Station taps another creature at sorcery speed to add
/// charge counters equal to its power. The reader and definition share
/// this activation. The thresholds on the card are separate (CR 722).
/// </summary>
internal static class Station
{
    internal const string Keyword = "Station";

    private static readonly ActivatedAbilityDef Ability = new(
        Seq.Of<CostDef>(new CostDef.TapPermanents(1, "creature", excludeSource: true) { PowerCounts = true }), default,
        new EffectDef.PutCountedCounters(new Affected.ThisObject(), CounterType.Charge, new QuantityDef.TappedCreaturePower()),
        TimingDef.Sorcery);

    internal static ActivatedAbilityDef Frame() => Ability;

    // The effect is asked first: comparing two records walks their costs, and every activated ability is asked.
    internal static bool Is(AbilityDef ability) =>
        ability is ActivatedAbilityDef { Effect: EffectDef.PutCountedCounters { Count: QuantityDef.TappedCreaturePower } }
        && Ability.Equals(ability);
}

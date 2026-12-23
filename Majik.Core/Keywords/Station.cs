using Majik.Core.Layers;
using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 702.184a — station: "Tap another untapped creature you control: Put a number of charge counters on this
/// permanent equal to the tapped creature's power. Activate only as a sorcery." An ordinary activated ability: the text
/// reader and a definition share the one frame. What a station card has at N or more counters (CR 721) is not part of
/// this ability.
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

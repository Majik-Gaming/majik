using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CountedPowerToughnessDefCase : FrameCase<CountedPowerToughnessDef>
{
    private static readonly CopyReading Characteristic = new("the copy's characteristic-defining count", (copy, _) =>
        [CopyEffects.CopiableValuesOf(copy).Spec.DefinedPowerToughness?.SourceIndependentCount]);

    private static Quantity Yours(CardSubtype subtype) =>
        Quantity.Count(Selector.Permanents(ObjectFilter.Is(subtype) & ObjectFilter.YouControl));

    protected override CountedPowerToughnessDef Make() => new(Yours(CardSubtype.Forest), Yours(CardSubtype.Forest));

    protected override Shown<BuiltAbility> Built(CountedPowerToughnessDef frame) =>
        Shown<BuiltAbility>.Nothing("the creature stores the all-zone characteristic directly");

    protected override Shown<CopySighting> OnACopy(CountedPowerToughnessDef frame) =>
        // CR 707.10: only a count that asks nothing of a source is carried with the copy's card.
        Shown<CopySighting>.Of(new CopySighting(Characteristic, frame.Power == frame.Toughness
            && frame.Power is Quantity.CountOf { Selector: ZoneSelector zone } && LiveDefinition.NeedsNoSource(zone.Filter)
                ? frame.Power : null));

    internal override IEnumerable<object> Different() =>
        [Make() with { Power = Yours(CardSubtype.Island) }, Make() with { Toughness = null }];
}

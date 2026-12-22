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
        Shown<CopySighting>.Of(new CopySighting(Characteristic, frame.Bind().SourceIndependentCount));

    internal override IEnumerable<object> Different() =>
        [Make() with { Power = Yours(CardSubtype.Island) }, Make() with { Toughness = null }];
}

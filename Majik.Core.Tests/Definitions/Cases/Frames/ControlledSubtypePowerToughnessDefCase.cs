using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ControlledSubtypePowerToughnessDefCase : FrameCase<ControlledSubtypePowerToughnessDef>
{
    private static readonly CopyReading Characteristic = new("the copy's characteristic-defining count", (copy, _) =>
        [CopyEffects.CopiableValuesOf(copy).Spec.DefinedPowerToughness?.SourceIndependentCount]);

    protected override ControlledSubtypePowerToughnessDef Make() => new(CardType.Land, CardSubtype.Forest);

    protected override Shown<BuiltAbility> Built(ControlledSubtypePowerToughnessDef frame) =>
        Shown<BuiltAbility>.Nothing("the creature stores the all-zone characteristic directly");

    protected override Shown<CopySighting> OnACopy(ControlledSubtypePowerToughnessDef frame) =>
        Shown<CopySighting>.Of(new CopySighting(Characteristic,
            Quantity.Count(Selector.Permanents(ObjectFilter.YouControl & ObjectFilter.Is(frame.Type) & ObjectFilter.Is(frame.Subtype)))));

    internal override IEnumerable<object> Different() =>
        [Make() with { Type = CardType.Creature }, Make() with { Subtype = CardSubtype.Island }];
}

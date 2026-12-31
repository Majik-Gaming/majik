using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LookAssignmentsCase : RecordCase<EffectDef.LookAssignments>
{
    protected override EffectDef.LookAssignments Make() => new(new QuantityDef.Fixed(4), new QuantityDef.Fixed(2),
        EffectDef.LookRemainder.ToGraveyard);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Count = new QuantityDef.X() },
        Make() with { Keep = new QuantityDef.Fixed(1) },
        Make() with { Remainder = EffectDef.LookRemainder.RandomBottom },
        Make() with { UpTo = true },
        Make() with { Wording = EffectDef.AssignmentWording.ThoseCards },
    ];
}

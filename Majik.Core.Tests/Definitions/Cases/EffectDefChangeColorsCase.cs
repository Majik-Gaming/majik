using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ChangeColorsCase : RecordCase<EffectDef.ChangeColors>
{
    protected override EffectDef.ChangeColors Make() =>
        new(new Affected.Target(0), Seq.Of(ManaColor.Green), ColorChangeChoice.Fixed, DurationDef.UntilEndOfTurn);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { Who = new Affected.Target(1) },
        Make() with { Colors = Seq.Of(ManaColor.White) },
        Make() with { Choice = ColorChangeChoice.One },
        Make() with { Duration = DurationDef.Indefinite },
        Make() with { InAddition = true },
        Make() with { DurationFirst = true },
    ];
}

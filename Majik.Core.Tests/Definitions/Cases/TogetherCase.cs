using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="EffectDef.Together"/> (Project item 350776190).</summary>
internal sealed class EffectDefTogetherCase : RecordCase<EffectDef.Together>
{
    private static EffectDef Control => new EffectDef.GainControl(0);
    private static EffectDef Pump => EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(1), QuantityDef.Of(1));

    protected override EffectDef.Together Make() => new(Seq.Of(Control, Pump));

    internal override IEnumerable<object> Different() => [new EffectDef.Together(Seq.Of(Pump, Control))];

    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new EffectDef.Together(Seq.Of(Control)))];
}

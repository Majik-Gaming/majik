using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DiscardThenDrawThatManyCase : RecordCase<EffectDef.DiscardThenDrawThatMany>
{
    protected override EffectDef.DiscardThenDrawThatMany Make() => new();

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.DiscardThenDrawThatMany(EffectDef.RedrawDiscard.OptionalWholeHand),
        new EffectDef.DiscardThenDrawThatMany(EffectDef.RedrawDiscard.WholeHand, new QuantityDef.Fixed(3)),
        new EffectDef.DiscardThenDrawThatMany(EffectDef.RedrawDiscard.WholeHand, SaysEqual: true),
        new EffectDef.DiscardThenDrawThatMany(EffectDef.RedrawDiscard.WholeHand) { Who = new() },
        new EffectDef.DiscardThenDrawThatMany(EffectDef.RedrawDiscard.OptionalWholeHandThen,
            new QuantityDef.Fixed(2), Join: EffectDef.StepJoin.And),
    ];
}

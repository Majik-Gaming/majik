using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefWhereXCase : RecordCase<EffectDef.WhereX>
{
    protected override EffectDef.WhereX Make() =>
        new(QuantityDef.Of(3), new EffectDef.Draw(QuantityDef.AnnouncedX));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.WhereX(QuantityDef.Of(4), new EffectDef.Draw(QuantityDef.AnnouncedX)),
        new EffectDef.WhereX(QuantityDef.Of(3), new EffectDef.GainLife(QuantityDef.AnnouncedX)),
        Make() with { AmountPlacement = CountedSentence.Placement.AfterInstruction },
        Make() with { Domain = true },
        Make() with { SweepSubject = true },
    ];
}

using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class BecomeCopyOfTriggeringPermanentCase : RecordCase<EffectDef.BecomeCopyOfTriggeringPermanent>
{
    protected override EffectDef.BecomeCopyOfTriggeringPermanent Make() =>
        new("this creature", new CopyExceptionsDef(AddSupertypes: Seq.Of(CardSupertype.Legendary)));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.BecomeCopyOfTriggeringPermanent("it", new CopyExceptionsDef(AddSupertypes: Seq.Of(CardSupertype.Legendary))),
        new EffectDef.BecomeCopyOfTriggeringPermanent("this creature"),
    ];
}

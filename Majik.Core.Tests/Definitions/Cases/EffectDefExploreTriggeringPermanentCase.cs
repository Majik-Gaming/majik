using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefExploreTriggeringPermanentCase : RecordCase<EffectDef.ExploreTriggeringPermanent>
{
    protected override EffectDef.ExploreTriggeringPermanent Make() => new();

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.ExploreTriggeringPermanent(new Affected.ThisObject()),
        new EffectDef.ExploreTriggeringPermanent(new Affected.Target(0)),
        new EffectDef.ExploreTriggeringPermanent(Count: 2),
    ];
}

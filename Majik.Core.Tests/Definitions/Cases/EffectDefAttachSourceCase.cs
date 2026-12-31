using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefAttachSourceCase : RecordCase<EffectDef.AttachSource>
{
    protected override EffectDef.AttachSource Make() => new("this Equipment", new Affected.Target(0));

    internal override IEnumerable<object> Different() =>
        [new EffectDef.AttachSource("it", new Affected.Target(0)),
            new EffectDef.AttachSource("this Equipment", new Affected.TriggeringPermanent("that creature"))];
}

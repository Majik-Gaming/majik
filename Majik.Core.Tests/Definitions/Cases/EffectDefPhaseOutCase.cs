using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefPhaseOutCase : RecordCase<EffectDef.PhaseOut>
{
    protected override EffectDef.PhaseOut Make() =>
        new(new Affected.Target(0, JoinedSource: new Affected.ThisObject("it")));

    internal override IEnumerable<object> Different() =>
        [Make() with { Who = new Affected.Target(0) }, Make() with { Who = new Affected.ThisObject("this creature") }];
}

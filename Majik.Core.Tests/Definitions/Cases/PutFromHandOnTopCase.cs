using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class PutFromHandOnTopCase : RecordCase<EffectDef.PutFromHandOnTop>
{
    protected override EffectDef.PutFromHandOnTop Make() => new(2);

    internal override IEnumerable<object> Different() => [new EffectDef.PutFromHandOnTop(1)];
}

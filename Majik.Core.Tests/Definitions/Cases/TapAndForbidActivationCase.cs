using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TapAndForbidActivationCase : RecordCase<EffectDef.TapAndForbidActivation>
{
    protected override EffectDef.TapAndForbidActivation Make() => new(new Affected.Target(0));
}

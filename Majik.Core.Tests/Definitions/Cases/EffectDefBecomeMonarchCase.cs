using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefBecomeMonarchCase : RecordCase<EffectDef.BecomeMonarch>
{
    protected override EffectDef.BecomeMonarch Make() => new();
}

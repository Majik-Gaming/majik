using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SetBasePtCase : RecordCase<EffectDef.SetBasePt>
{
    protected override EffectDef.SetBasePt Make() => new(new Affected.Target(0), 5, 5);
}

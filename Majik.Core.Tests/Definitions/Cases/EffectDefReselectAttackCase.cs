using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReselectAttackCase : RecordCase<EffectDef.ReselectAttack>
{
    protected override EffectDef.ReselectAttack Make() => new(new Affected.Target(0));
}

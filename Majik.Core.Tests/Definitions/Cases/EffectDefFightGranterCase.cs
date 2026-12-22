using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefFightGranterCase : RecordCase<EffectDef.FightGranter>
{
    protected override EffectDef.FightGranter Make() => new();
}

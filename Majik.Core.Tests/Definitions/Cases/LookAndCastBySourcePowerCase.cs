using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LookAndCastBySourcePowerCase : RecordCase<EffectDef.LookAndCastBySourcePower>
{
    protected override EffectDef.LookAndCastBySourcePower Make() => new(7, new("this creature"));
}

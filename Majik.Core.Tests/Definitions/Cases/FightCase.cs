using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class FightCase : RecordCase<EffectDef.Fight>
{
    protected override EffectDef.Fight Make() => new(0, 1);

    internal override IEnumerable<object> Different() =>
    [
        Make() with { First = 1 },
        Make() with { Second = 0 },
    ];
}

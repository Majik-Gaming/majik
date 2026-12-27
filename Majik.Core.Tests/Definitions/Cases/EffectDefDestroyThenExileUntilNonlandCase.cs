using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefDestroyThenExileUntilNonlandCase : RecordCase<EffectDef.DestroyThenExileUntilNonland>
{
    protected override EffectDef.DestroyThenExileUntilNonland Make() => new(new Affected.Target(0));

    internal override IEnumerable<object> Different() => [new EffectDef.DestroyThenExileUntilNonland(new Affected.Target(1))];
}

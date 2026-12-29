using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefConniveSelfCase : RecordCase<EffectDef.ConniveSelf>
{
    protected override EffectDef.ConniveSelf Make() => new(1);
    internal override IEnumerable<object> Different() => [new EffectDef.ConniveSelf(2)];
}

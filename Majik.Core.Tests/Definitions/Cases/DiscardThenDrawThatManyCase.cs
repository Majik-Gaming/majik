using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DiscardThenDrawThatManyCase : RecordCase<EffectDef.DiscardThenDrawThatMany>
{
    protected override EffectDef.DiscardThenDrawThatMany Make() => new();
}

using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReturnToOwnersHandCase : RecordCase<EffectDef.ReturnToOwnersHand>
{
    protected override EffectDef.ReturnToOwnersHand Make() => new(new Affected.Target(0));

    internal override IEnumerable<object> Different() => [new EffectDef.ReturnToOwnersHand(new Affected.Target(1))];
}

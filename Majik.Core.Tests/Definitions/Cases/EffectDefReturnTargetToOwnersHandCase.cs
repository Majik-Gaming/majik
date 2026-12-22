using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReturnTargetToOwnersHandCase : RecordCase<EffectDef.ReturnTargetToOwnersHand>
{
    protected override EffectDef.ReturnTargetToOwnersHand Make() => new(0);

    internal override IEnumerable<object> Different() => [new EffectDef.ReturnTargetToOwnersHand(1)];
}

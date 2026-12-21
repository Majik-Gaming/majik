using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReturnSelfToOwnersHandCase : RecordCase<EffectDef.ReturnSelfToOwnersHand>
{
    protected override EffectDef.ReturnSelfToOwnersHand Make() => new("this enchantment");

    internal override IEnumerable<object> Different() => [new EffectDef.ReturnSelfToOwnersHand("this artifact")];
}

using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DiscardedCardManaValueCase : RecordCase<QuantityDef.DiscardedCardManaValue>
{
    protected override QuantityDef.DiscardedCardManaValue Make() => new();
}

internal sealed class MillTargetCase : RecordCase<EffectDef.MillTarget>
{
    protected override EffectDef.MillTarget Make() => new(new Affected.Target(0), new QuantityDef.DiscardedCardManaValue());

    internal override IEnumerable<object> Different() => [new EffectDef.MillTarget(new Affected.Target(1), QuantityDef.Of(2))];
}

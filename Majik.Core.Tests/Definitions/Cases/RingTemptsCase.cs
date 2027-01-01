using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class RingTemptsCase : RecordCase<TriggerDef.RingTempts>
{
    protected override TriggerDef.RingTempts Make() => new();
    internal override IEnumerable<object> Different() => [new TriggerDef.RingTempts(true)];
}

internal sealed class NoRingBearerCase : RecordCase<ConditionDef.NoRingBearer>
{
    protected override ConditionDef.NoRingBearer Make() => new();
}

internal sealed class ChoseOtherRingBearerCase : RecordCase<ConditionDef.ChoseOtherRingBearer>
{
    protected override ConditionDef.ChoseOtherRingBearer Make() => new("Fixture Mage");
    internal override IEnumerable<object> Different() => [new ConditionDef.ChoseOtherRingBearer("Fixture Bard")];
}

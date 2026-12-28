using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefExpendCase : RecordCase<TriggerDef.Expend>
{
    protected override TriggerDef.Expend Make() => new(4);

    internal override IEnumerable<object> Different() => [new TriggerDef.Expend(5), new TriggerDef.Expend(1)];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new TriggerDef.Expend(0)),
        Refuse(() => new TriggerDef.Expend(-4)),
    ];
}

using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefCreaturesYouControlTotalPowerCase : RecordCase<ConditionDef.CreaturesYouControlTotalPower>
{
    protected override ConditionDef.CreaturesYouControlTotalPower Make() => new ConditionDef.CreaturesYouControlTotalPower(8);

    internal override IEnumerable<object> Different() => [new ConditionDef.CreaturesYouControlTotalPower(10)];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new ConditionDef.CreaturesYouControlTotalPower(0)),
        Refuse(() => new ConditionDef.CreaturesYouControlTotalPower(-1)),
    ];
}

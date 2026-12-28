using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="ConditionDef.AnOpponentWasDealtDamage"/> (#5662).</summary>
internal sealed class ConditionDefAnOpponentWasDealtDamageCase : RecordCase<ConditionDef.AnOpponentWasDealtDamage>
{
    protected override ConditionDef.AnOpponentWasDealtDamage Make() => new ConditionDef.AnOpponentWasDealtDamage(7);

    internal override IEnumerable<object> Different() => [new ConditionDef.AnOpponentWasDealtDamage(5)];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new ConditionDef.AnOpponentWasDealtDamage(0)),
        Refuse(() => new ConditionDef.AnOpponentWasDealtDamage(-1)),
    ];
}

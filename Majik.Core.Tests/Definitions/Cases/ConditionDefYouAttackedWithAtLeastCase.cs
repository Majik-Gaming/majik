using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="ConditionDef.YouAttackedWithAtLeast"/> (#5662).</summary>
internal sealed class ConditionDefYouAttackedWithAtLeastCase : RecordCase<ConditionDef.YouAttackedWithAtLeast>
{
    protected override ConditionDef.YouAttackedWithAtLeast Make() => new ConditionDef.YouAttackedWithAtLeast(3);

    internal override IEnumerable<object> Different() => [new ConditionDef.YouAttackedWithAtLeast(2)];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new ConditionDef.YouAttackedWithAtLeast(0)),
        Refuse(() => new ConditionDef.YouAttackedWithAtLeast(-1)),
    ];
}

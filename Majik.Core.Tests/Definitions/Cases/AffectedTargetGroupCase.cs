using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AffectedTargetGroupCase : RecordCase<Affected.TargetGroup>
{
    protected override Affected.TargetGroup Make() => new(Seq.Of(0, 1));

    internal override IEnumerable<object> Different() =>
        [new Affected.TargetGroup(Seq.Of(1, 0)), new Affected.TargetGroup(Seq.Of(0, 2))];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new Affected.TargetGroup(Seq.Of(0))),
        Refuse(() => new Affected.TargetGroup(Seq.Of(-1, 0))),
        Refuse(() => new Affected.TargetGroup(Seq.Of(0, 0))),
    ];
}

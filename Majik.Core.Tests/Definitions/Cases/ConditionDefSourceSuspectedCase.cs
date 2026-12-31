using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefSourceSuspectedCase : RecordCase<ConditionDef.SourceSuspected>
{
    protected override ConditionDef.SourceSuspected Make() => new(new Affected.ThisObject("it"), false);

    internal override IEnumerable<object> Different() => [new ConditionDef.SourceSuspected(new Affected.ThisObject("this creature"), true)];
}

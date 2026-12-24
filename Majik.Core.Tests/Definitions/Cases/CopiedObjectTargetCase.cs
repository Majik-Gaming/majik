using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CopiedObjectTargetCase : RecordCase<CopiedObject.Target>
{
    protected override CopiedObject.Target Make() => new(0);

    internal override IEnumerable<object> Different() => [new CopiedObject.Target(1)];
}

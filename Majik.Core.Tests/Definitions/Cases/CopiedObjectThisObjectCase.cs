using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CopiedObjectThisObjectCase : RecordCase<CopiedObject.ThisObject>
{
    protected override CopiedObject.ThisObject Make() => new("this creature");

    internal override IEnumerable<object> Different() => [new CopiedObject.ThisObject("it")];
}

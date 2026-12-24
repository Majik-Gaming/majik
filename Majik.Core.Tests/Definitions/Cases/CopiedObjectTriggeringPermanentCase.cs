using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CopiedObjectTriggeringPermanentCase : RecordCase<CopiedObject.TriggeringPermanent>
{
    protected override CopiedObject.TriggeringPermanent Make() => new("it");

    internal override IEnumerable<object> Different() => [new CopiedObject.TriggeringPermanent("that creature")];
}

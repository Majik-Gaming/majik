using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefEchoAcquisitionCase : RecordCase<ConditionDef.EchoAcquisition>
{
    protected override ConditionDef.EchoAcquisition Make() => new();
}

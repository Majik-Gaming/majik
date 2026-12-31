using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class QuantityDefCreaturesBlockingItCase : RecordCase<QuantityDef.CreaturesBlockingIt>
{
    protected override QuantityDef.CreaturesBlockingIt Make() => new(FromEvent: true, OtherAttackers: true);
}

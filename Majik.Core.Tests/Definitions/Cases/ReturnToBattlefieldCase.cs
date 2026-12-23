using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ReturnToBattlefieldCase : RecordCase<ReturnTo.Battlefield>
{
    protected override ReturnTo.Battlefield Make() => new();

    internal override IEnumerable<object> Different() => [new ReturnTo.Battlefield(Tapped: true)];
}

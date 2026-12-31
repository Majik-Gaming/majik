using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AffectedArrivedAfterDepartureCase : RecordCase<Affected.ArrivedAfterDeparture>
{
    protected override Affected.ArrivedAfterDeparture Make() => new();

    internal override IEnumerable<object> Different() => [new Affected.ArrivedAfterDeparture(SaysIt: true)];
}

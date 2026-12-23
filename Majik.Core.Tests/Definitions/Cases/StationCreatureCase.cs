using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class StationCreatureCase : RecordCase<StationCreature>
{
    protected override StationCreature Make() => new(4, 4);
}

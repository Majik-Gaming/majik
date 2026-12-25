using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefSourceInZoneCase : RecordCase<ConditionDef.SourceInZone>
{
    protected override ConditionDef.SourceInZone Make() => new(ZoneType.Graveyard);
}

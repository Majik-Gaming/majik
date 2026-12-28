using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AffectedAllGraveyardCardsCase : RecordCase<Affected.AllGraveyardCards>
{
    protected override Affected.AllGraveyardCards Make() =>
        new(new ObjectFilter.GraveyardArrival(ZoneType.Battlefield));
}

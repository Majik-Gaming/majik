using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Another permanent, or one that is attached, leaves the battlefield or dies (CR 603.6c, 700.4).</summary>
internal sealed class WatchedDepartureRow : TriggerEventRow
{
    internal override string Id => "departure";

    internal override TriggerOffer Offers => TriggerOffer.Source | TriggerOffer.Object;

    internal override bool ReservesRecords => true;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.ObjectLeaves;
}

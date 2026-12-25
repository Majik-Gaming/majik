using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Another permanent, or one that is attached, leaves the battlefield or dies (CR 603.6c, 700.4).</summary>
internal sealed class WatchedDepartureRow : TriggerEventRow
{
    internal override string Id => "departure";

    internal override bool LooksBack => true;

    // CR 704.5m: the Aura whose enchanted permanent left is in the graveyard as the ability resolves, so it is no permanent to
    // change (CR 400.7). An Equipment stays on the battlefield.
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Once | TriggerOffer.NewToken
        | (trigger is TriggerDef.ObjectLeaves { Host.Attachment: Attachment.Enchanted }
            ? TriggerOffer.Source : TriggerOffer.Source | TriggerOffer.SourcePermanent);

    internal override bool ReservesRecords => true;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.ObjectLeaves;
}

using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Another permanent enters, one by one or once for those that move together (CR 603.6a, 603.2c). An entry spelled
/// "When", and one that asks how the permanent entered, are not watched.</summary>
internal sealed class WatchedEntryRow : TriggerEventRow
{
    internal override string Id => "entry";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent;

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectEnters { SaysWhen: false, NotPutWithThisAbility: false };
}

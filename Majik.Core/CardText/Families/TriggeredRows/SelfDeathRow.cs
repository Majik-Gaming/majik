using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When this [permanent] dies" (CR 603.6c, 603.10a, 700.4). The source is known as it last was and is no
/// permanent to change: the card is a new object (CR 400.7).</summary>
internal sealed class SelfDeathRow : TriggerEventRow
{
    internal override string Id => "self-death";

    internal override bool LooksBack => true;

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.Once;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.DiesSelf;
}

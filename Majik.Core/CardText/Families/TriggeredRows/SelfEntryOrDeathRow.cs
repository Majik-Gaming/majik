using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"When [this creature] enters or dies", or "enters or is put into a graveyard from the battlefield" (CR 603.6a,
/// 603.6c, 603.10a, 700.4): one ability for either event. The death looks back and leaves no permanent to change (CR 400.7),
/// so nothing that changes the source is handed.</summary>
internal sealed class SelfEntryOrDeathRow : TriggerEventRow
{
    internal override string Id => "self-entry-or-death";

    internal override bool LooksBack => true;

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.EntersOrDiesSelf;
}

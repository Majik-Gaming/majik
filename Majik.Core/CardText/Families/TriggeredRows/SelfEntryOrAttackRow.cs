using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever [this creature] enters or attacks" (CR 603.6a, 508.3a): one ability for either event. It hands only what
/// both events do: an entry has no defending player, and a copy that enters could trigger it again without end.</summary>
internal sealed class SelfEntryOrAttackRow : TriggerEventRow
{
    internal override string Id => "self-entry-or-attack";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.SourcePermanent;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.EntersOrAttacksSelf;
}

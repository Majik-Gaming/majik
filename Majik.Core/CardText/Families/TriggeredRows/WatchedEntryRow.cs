using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Another permanent enters, one by one or once for those that move together (CR 603.6a, 603.2c). An entry spelled
/// "When", and one that asks how the permanent entered, are not watched.</summary>
internal sealed class WatchedEntryRow : TriggerEventRow
{
    internal override string Id => "entry";

    // The entrant is handed over only where "one or more" names none (CR 603.2c) and a token is no event of the head: a
    // copy of the entrant would else trigger the ability again without end (CR 104.4b). Once is handed there too, though a copy of the source has
    // the ability and sees the entries after it.
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | (trigger is TriggerDef.ObjectEnters { OneOrMore: false } entry && NoToken(entry.What)
            ? TriggerOffer.Object | TriggerOffer.Once : TriggerOffer.None);

    private static bool NoToken(ObjectFilter filter) => filter switch
    {
        ObjectFilter.Not { A: ObjectFilter.IsAToken } => true,
        ObjectFilter.And both => NoToken(both.A) || NoToken(both.B),
        _ => false,
    };

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectEnters { SaysWhen: false, NotPutWithThisAbility: false };
}

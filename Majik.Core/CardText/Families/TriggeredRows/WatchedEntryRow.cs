using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Another permanent enters, one by one or once for those that move together (CR 603.6a, 603.2c). An entry spelled
/// "When", and one that asks how the permanent entered, are not watched.</summary>
internal sealed class WatchedEntryRow : TriggerEventRow
{
    internal override string Id => "entry";

    // "One or more" names no one entrant (CR 603.2c). A head that says "nontoken" sees no token, so it hands Once.
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | (trigger is TriggerDef.ObjectEnters { OneOrMore: false } entry
            ? TriggerOffer.Object | (NoToken(entry.What) ? TriggerOffer.Once : TriggerOffer.None) : TriggerOffer.None)
        // "One or more nontoken" sees no token either.
        | (trigger is TriggerDef.ObjectEnters seen && NoToken(seen.What) ? TriggerOffer.NewToken : TriggerOffer.None)
        // A creature token is no land either.
        | (trigger is TriggerDef.ObjectEnters land && LandOnly(land.What)
            ? TriggerOffer.NoLandToken | TriggerOffer.NoLandCopy : TriggerOffer.None);

    private static bool LandOnly(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Land } => true,
        ObjectFilter.And both => LandOnly(both.A) || LandOnly(both.B),
        _ => false,
    };

    private static bool NoToken(ObjectFilter filter) => filter switch
    {
        ObjectFilter.Not { A: ObjectFilter.IsAToken } => true,
        ObjectFilter.And both => NoToken(both.A) || NoToken(both.B),
        _ => false,
    };

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectEnters { SaysWhen: false, NotPutWithThisAbility: false };
}

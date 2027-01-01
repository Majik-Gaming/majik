using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent enters, including the source when the words name it, one by one or once for those that move
/// together (CR 603.6a, 603.2c). A source the words name gives one firing for its own entry, also when it matches the noun;
/// every other entrant is matched by its settled characteristics on the battlefield.
/// Entry qualifications about how the permanent entered have their own readers.</summary>
internal sealed class WatchedEntryRow : TriggerEventRow
{
    internal override string Id => "entry";

    // "One or more" names no one entrant (CR 603.2c). A copy with its own ability still sees its own entry.
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | (trigger is TriggerDef.ObjectEnters { OneOrMore: false } entry
            // "Its controller" is whoever controls the entrant as the ability resolves (CR 608.2h).
            ? TriggerOffer.Object | TriggerOffer.ObjectController | (!entry.OrSelf && NoToken(entry.What) ? TriggerOffer.Once : TriggerOffer.None)
                | (CreatureOnly(entry.What) && (!entry.OrSelf || entry.PrintedReference == "this creature")
                    ? TriggerOffer.BattlefieldCreature : TriggerOffer.None)
                | (NamesCreature(entry.What) && (!entry.OrSelf || entry.PrintedReference == "this creature")
                    ? TriggerOffer.DamageDealer : TriggerOffer.None)
            : TriggerOffer.None)
        // "One or more nontoken" sees no token either.
        | (trigger is TriggerDef.ObjectEnters seen && NoToken(seen.What) ? TriggerOffer.NewToken : TriggerOffer.None)
        | (trigger is TriggerDef.ObjectEnters creatures && NamesCreature(creatures.What)
            ? TriggerOffer.NoIncubator : TriggerOffer.None)
        // A creature token is no land either.
        | (trigger is TriggerDef.ObjectEnters land && LandOnly(land.What)
            ? TriggerOffer.NoLandToken | (land.OrSelf ? TriggerOffer.None : TriggerOffer.NoLandCopy) : TriggerOffer.None);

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

    private static bool CreatureOnly(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Creature } => true,
        ObjectFilter.And both => CreatureOnly(both.A) || CreatureOnly(both.B),
        _ => false,
    };

    /// <summary>Whether only a creature can be what the words name. An Incubator enters as a noncreature artifact
    /// (CR 111.10i), so such an entry never sees one.</summary>
    internal static bool NamesCreature(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Creature } => true,
        ObjectFilter.HasCardSubtype subtype => SubtypeClasses.PermanentType(subtype.Subtype) == CardType.Creature,
        ObjectFilter.And both => NamesCreature(both.A) || NamesCreature(both.B),
        ObjectFilter.Or either => NamesCreature(either.A) && NamesCreature(either.B),
        _ => false,
    };

    // CR 104.4b, 603.6a. The new predefined token can itself enter as a watched permanent.
    // A Role token is an enchantment and no creature (CR 111.10).
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) =>
        trigger is TriggerDef.ObjectEnters entry && !NoToken(entry.What) && !LandOnly(entry.What)
        && (effect is EffectDef.CreatePredefinedTokens || effect is EffectDef.CreateRole && !CreatureOnly(entry.What));

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectEnters { NotPutWithThisAbility: false } entry
        && (!entry.SaysWhen || !entry.OneOrMore);
}

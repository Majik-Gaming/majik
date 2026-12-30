using Majik.Core.Cards.Types;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    /// <summary>The terms of a group's filter.</summary>
    internal static class GroupTerms
    {
        internal static bool Has(ObjectFilter filter, ObjectFilter term) => filter.Equals(term) || filter switch
        {
            ObjectFilter.And(var a, var b) => Has(a, term) || Has(b, term),
            ObjectFilter.Or(var a, var b) => Has(a, term) || Has(b, term),
            _ => false,
        };

        /// <summary>Whether every term is one the games of this family play. A group held to a keyword cannot give one,
        /// and no group held to power or toughness is read: a keyword held to a keyword and a change held to
        /// what it changes would depend on themselves (CR 613.8).</summary>
        internal static bool Reads(ObjectFilter filter, bool grantsKeywords) => filter switch
        {
            ObjectFilter.And(var a, var b) => Reads(a, grantsKeywords) && Reads(b, grantsKeywords),
            ObjectFilter.Or(var a, var b) => Reads(a, grantsKeywords) && Reads(b, grantsKeywords),
            ObjectFilter.Not(var a) => Reads(a, grantsKeywords),
            ObjectFilter.WithKeyword => !grantsKeywords,
            ObjectFilter.WithAttached { Attachment: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Aura or CardSubtype.Equipment } }
                or ObjectFilter.IsTappedNow or ObjectFilter.IsModified or ObjectFilter.IsCommander => true,
            ObjectFilter.HasCardType or ObjectFilter.HasCardSupertype or ObjectFilter.HasCardSubtype
                or ObjectFilter.IsHistoricObject
                or ObjectFilter.HasColor or ObjectFilter.IsAToken or ObjectFilter.NotTheSource
                or ObjectFilter.ControlledByYou or ObjectFilter.ControlledByAnOpponent or ObjectFilter.IsAttackingNow
                or ObjectFilter.EnteredThisTurn or ObjectFilter.WithCounters or ObjectFilter.PermanentManaValue
                or ObjectFilter.ColorsCounted or ObjectFilter.HasChosenCreatureType or ObjectFilter.HasChosenColor
                or ObjectFilter.AnyObject => true,
            _ => false,
        };
    }
}

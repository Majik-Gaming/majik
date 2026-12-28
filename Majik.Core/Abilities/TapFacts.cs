using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Abilities;

/// <summary>The questions a tapped-for-mana trigger may ask of the tapped permanent (CR 106.12): its card types,
/// subtypes and supertypes, and whether it is a token. Nothing else, so two sources that answer alike are
/// interchangeable to the payment planner. A permanent that left as it was tapped is asked what it was
/// (CR 608.2h).</summary>
internal static class TapFacts
{
    internal static bool Reads(ObjectFilter filter) => filter switch
    {
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype
            or ObjectFilter.HasCardSupertype or ObjectFilter.IsHistoricObject or ObjectFilter.IsAToken => true,
        ObjectFilter.And(var a, var b) => Reads(a) && Reads(b),
        ObjectFilter.Or(var a, var b) => Reads(a) && Reads(b),
        ObjectFilter.Not(var inner) => Reads(inner),
        _ => false,
    };

    /// <param name="tapped">The object the permanent was as it was tapped; null when it is still being asked about
    /// (the payment planner's dry run).</param>
    internal static bool Matches(ObjectFilter filter, Permanent permanent, ObjectRef? tapped)
    {
        var departed = tapped is { } was && (permanent.Zone != Zones.ZoneType.Battlefield || permanent.Ref != was)
            ? permanent.Memory?.Of(was)?.DamageCharacteristics : null;
        return Holds(filter);

        bool Holds(ObjectFilter asked) => asked switch
        {
            ObjectFilter.AnyObject => true,
            ObjectFilter.HasCardType(var type) => departed is { } old ? old.Types.Contains(type) : CurrentCharacteristics.HasType(permanent, type),
            ObjectFilter.HasCardSubtype(var type) => departed is { } old ? old.Subtypes.Contains(type) : CurrentCharacteristics.HasSubtype(permanent, type),
            ObjectFilter.HasCardSupertype(var type) => departed is { } old
                ? old.Supertypes.Contains(type) : permanent.HasEffectiveSupertype(type),
            ObjectFilter.IsHistoricObject => departed is { } old
                ? HistoricCharacteristics.Matches(old) : HistoricCharacteristics.Matches(permanent),
            ObjectFilter.IsAToken => permanent.IsToken,
            ObjectFilter.And(var a, var b) => Holds(a) && Holds(b),
            ObjectFilter.Or(var a, var b) => Holds(a) || Holds(b),
            ObjectFilter.Not(var inner) => !Holds(inner),
            _ => throw new NotSupportedException($"A tapped-for-mana trigger cannot ask {asked}."),
        };
    }
}

using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    // CR 717.2a. Class levels retain their section frame and use the same live group and ward reading.
    internal static StaticWardGrantDef? ReadSectionWard(string text) =>
        StaticClause.ReadGroupBonus(text) is { Size: null, Condition: null, Keywords: [var item] } bonus
        && WardItem().Match(item) is { Success: true } ward
            ? new(GroupInSection(bonus.Members.Filter), Number(ward.Groups[1].Value)) : null;

    // Preserve the shape of the existing Class definition.
    private static ObjectFilter GroupInSection(ObjectFilter group) =>
        group is ObjectFilter.And(ObjectFilter.And(ObjectFilter.AnyObject, ObjectFilter.ControlledByYou), ObjectFilter.WithCounters counter)
            ? counter & ObjectFilter.YouControl : group;
}

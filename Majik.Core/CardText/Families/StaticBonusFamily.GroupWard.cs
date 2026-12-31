using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    // CR 717.2a. Class levels retain their section frame and use the same live group and ward reading.
    internal static StaticWardGrantDef? ReadSectionWard(string text) =>
        StaticClause.ReadGroupBonus(text) is { Size: null, Condition: null, Keywords: [var item] } bonus
        && Given(item) is AbilityDef.Keyword { Name: Ward, Value: int price }
            ? new(GroupInSection(bonus.Members.Filter), price) : null;

    // Preserve the shape of the existing Class definition.
    private static ObjectFilter GroupInSection(ObjectFilter group) =>
        group is ObjectFilter.And(ObjectFilter.And(ObjectFilter.AnyObject, ObjectFilter.ControlledByYou), ObjectFilter.WithCounters counter)
            ? counter & ObjectFilter.YouControl : group;
}

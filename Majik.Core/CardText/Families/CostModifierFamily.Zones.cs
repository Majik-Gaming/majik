using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class CostModifierFamily
{
    internal static CostModifierDef? ReadDomainReduction(string line) =>
        OwnSpellCostFamily.One(line) is { Quantity: QuantityDef.InView { Expression: Quantity.BasicLandTypesOf } } frame ? frame : null;

    // The template-only fallback already accounts for these two reducers on their factory cards.
    // A newly understood printed cost still needs its own registered ability before a spell may use a template.
    internal static bool HasBuiltTemplateReduction(string line) =>
        ReadSpellReduction(line) is not null
        || OwnSpellCostFamily.One(line) is { Operation: CostOperation.Reduce, Quantity: null } cost
        && cost.Pips == default && cost is
        {
            Generic: 2,
            Requirement: ConditionDef.YouControlBoth
            {
                First: ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature }, ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Human }),
                Second: ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature },
                    ObjectFilter.Not(ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Human })),
            },
        } or { Generic: 1, Requirement: ConditionDef.YouControl { Filter: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Otter } } };
}

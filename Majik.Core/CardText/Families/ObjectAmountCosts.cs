using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The single sacrifice the instruction's possessive names (CR 601.2h, 608.2h).</summary>
internal static class ObjectAmountCosts
{
    internal static bool PaysOneCreature(IEnumerable<CostDef> costs) =>
        OnlySacrifice(costs) is { Filter: var filter } && RequiresCreature(filter);

    private static bool RequiresCreature(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: Cards.Types.CardType.Creature } => true,
        ObjectFilter.And(var left, var right) => RequiresCreature(left) || RequiresCreature(right),
        ObjectFilter.Or(var left, var right) => RequiresCreature(left) && RequiresCreature(right),
        _ => false,
    };

    internal static bool PaysOneArtifact(IEnumerable<CostDef> costs) =>
        OnlySacrifice(costs)?.Noun == "an artifact";

    internal static bool SpellPaysOneCreature(CardData.CardEntity? card) =>
        Costs.AdditionalCostSentence.Find(card?.OracleText) is { } words && PaysOneCreature(CastCostRows.ReadRequired(words));

    private static CostDef.Sacrifice? OnlySacrifice(IEnumerable<CostDef> costs) =>
        costs.Where(cost => cost is CostDef.Sacrifice or CostDef.SacrificeSelf).ToArray() is
        [CostDef.Sacrifice { Count: 1, Group: null } sacrifice] ? sacrifice : null;
}

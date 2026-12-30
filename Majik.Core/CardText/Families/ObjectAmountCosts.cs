using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The single sacrifice the instruction's possessive names (CR 601.2h, 608.2h).</summary>
internal static class ObjectAmountCosts
{
    internal static bool PaysOneCreature(IEnumerable<CostDef> costs) =>
        OnlySacrifice(costs)?.Noun is "a creature" or "another creature";

    internal static bool PaysOneArtifact(IEnumerable<CostDef> costs) =>
        OnlySacrifice(costs)?.Noun == "an artifact";

    private static CostDef.Sacrifice? OnlySacrifice(IEnumerable<CostDef> costs) =>
        costs.Where(cost => cost is CostDef.Sacrifice or CostDef.SacrificeSelf).ToArray() is
        [CostDef.Sacrifice { Count: 1, Group: null } sacrifice] ? sacrifice : null;
}

using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>The additional cost a cast pays for this part of a flashback cost (CR 601.2h, 702.34a). The parts a
    /// printed flashback cost may hold are those of <c>FlashbackCostRows</c>; any other is refused.</summary>
    internal IAdditionalCost AsAdditionalCost() => this switch
    {
        Life life => new PayLifeAdditionalCost(life.Amount),
        Sacrifice { Group: null } sacrifice =>
            new SacrificeFilteredCost(sacrifice.Filter, sacrifice.Count, "sacrifice " + sacrifice.Noun),
        TapPermanents { ExcludeSource: false } tap => new TapUntappedPermanentsAdditionalCost(
            tap.Count, tap.Object[..^" you control".Length], PermanentNoun.Parse(tap.Noun)!.Matches),
        Discard { Count: 1, Filter: null, Group: null } => new DiscardACardAdditionalCost(),
        _ => throw new NotSupportedException($"{GetType().Name} is no part of a flashback cost (CR 702.34a)."),
    };
}

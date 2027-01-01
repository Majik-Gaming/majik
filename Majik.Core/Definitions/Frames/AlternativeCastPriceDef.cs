using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

/// <summary>CR 118.9. A face's printed alternative cost, including spectacle and pitch evoke. It carries the price
/// and its parts in printed order. The keyword specifies when the price is allowed or the trigger paying it enables
/// (CR 702.137a, 702.74a).</summary>
internal sealed record AlternativeCastPriceDef(PrintedAlternativeCostSpec Price) : FrameDef
{
    // CR 614.12, 702.109a, 702.152a: the price's haste is a static ability of the permanent, so its entry is read with it.
    internal override IEnumerable<AbilityDef.Static> EntryStatics =>
        TurnCastPrice.Of(Price.Keyword) is { } row && (row.Brings & PriceBrings.Haste) != 0
            ? [EntryStaticAbilities.Conditional(new ObjectFilter.PricePaidWas(row.Keyword),
                Seq.Of<AbilityDef>(new AbilityDef.Keyword("Haste")))]
            : [];

    internal override void Materialize(FrameBuildContext context) => context.PrintedAlternativeCost(Price);
}

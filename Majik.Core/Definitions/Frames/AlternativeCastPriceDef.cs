using Majik.Core.Costs;

namespace Majik.Core.Definitions;

/// <summary>CR 118.9. A face's printed alternative cost, including spectacle and pitch evoke. It carries the price
/// and its parts in printed order. The keyword specifies when the price is allowed or the trigger paying it enables
/// (CR 702.118a, 702.74a).</summary>
internal sealed record AlternativeCastPriceDef(PrintedAlternativeCostSpec Price) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) => context.PrintedAlternativeCost(Price);
}

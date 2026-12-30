using Majik.Core.Costs;

namespace Majik.Core.Definitions;

/// <summary>CR 118.9. A face's printed "You may [cost] rather than pay this spell's mana cost": its condition, the life
/// it pays and the parts that take objects, in printed order. It replaces the mana cost once, whatever else is paid beside
/// it (CR 118.9a, 118.9d).</summary>
internal sealed record AlternativeCastPriceDef(PrintedAlternativeCostSpec Price) : FrameDef
{
    internal override void Materialize(FrameBuildContext context) => context.PrintedAlternativeCost(Price);
}

using Majik.Core.Cards;
using Majik.Core.Costs;

namespace Majik.Core.Definitions;

/// <summary>CR 113.6, 601.3. "You may cast this card from your graveyard using its blitz ability": the card may be cast
/// from its owner's graveyard for the price of that keyword and for no other price. Which price that is, and what it
/// brings, is the keyword's own (<see cref="TurnCastPrice"/>; CR 702.152a, 702.185a).</summary>
internal sealed record GraveyardKeywordCastDef(AlternativePriceKeyword Price) : FrameDef
{
    public AlternativePriceKeyword Price { get; } = Price is AlternativePriceKeyword.Blitz or AlternativePriceKeyword.Warp
        ? Price : throw new ArgumentException("Only blitz and warp are printed with a graveyard cast.", nameof(Price));

    internal override void Materialize(FrameBuildContext context) => context.PrintedGraveyardKeywordCast(Price);
}

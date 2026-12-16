using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Keywords;

namespace Majik.Core.Definitions;

/// <summary>Plain cycling (CR 702.29a): pay the printed price and discard this card from the hand to draw one card.</summary>
public sealed record CyclingDef : FrameDef
{
    public CyclingDef(CostDef price)
    {
        if (price is not (CostDef.Mana or CostDef.Life))
            throw new ArgumentException("Plain cycling requires a mana or life price.", nameof(price));
        Price = price;
    }

    public CostDef Price { get; }

    internal override void Materialize(FrameBuildContext context)
    {
        var card = context.Card;
        var owner = context.Owner;
        var price = Price.Bind(new CostContext(card, owner));
        context.AddMarker(new KeywordAbility(ZoneKeywords.Cycling, card, owner));
        context.Add(CyclingFactory.CreateAbility(card, price, AbilitySource.PrintedLine(this, out _), definition: this));
    }
}

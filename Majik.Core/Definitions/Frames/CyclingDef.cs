using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Keywords;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions;

/// <summary>Pay the printed price and discard this card from hand to draw one card, or to search for a card
/// matching the printed quality, reveal it and shuffle (CR 702.29a, CR 702.29e, CR 702.29f).</summary>
public sealed record CyclingDef : FrameDef
{
    public CyclingDef(CostDef price, params CyclingQuality[] quality)
    {
        if (price is not CostDef.Mana && (price is not CostDef.Life || quality.Length != 0))
            throw new ArgumentException("Cycling requires a mana price, or a life price without a search quality.", nameof(price));
        if (quality.Any(term => term is null))
            throw new ArgumentException("Every cycling quality term must be present.", nameof(quality));
        Price = price;
        Quality = new Seq<CyclingQuality>(quality);
    }

    [DefinitionConstructor]
    private static CyclingDef FromDefinition(CostDef price, Seq<CyclingQuality> quality = default) =>
        new(price, quality.ToArray());

    public CostDef Price { get; }
    public Seq<CyclingQuality> Quality { get; }

    internal string KeywordName => Quality.Count == 0 ? ZoneKeywords.Cycling : CyclingQuality.KeywordOf(Quality);

    internal override void Materialize(FrameBuildContext context)
    {
        var card = context.Card;
        var owner = context.Owner;
        var price = Price.Bind(new CostContext(card, owner));
        context.AddMarker(new KeywordAbility(ZoneKeywords.Cycling, card, owner));
        var printed = AbilitySource.PrintedLine(this, out _);
        if (Quality.Count == 0)
        {
            context.Add(CyclingFactory.CreateAbility(card, price, printed, definition: this));
            return;
        }

        context.AddMarker(new KeywordAbility(KeywordName, card, owner) { Parameter = ((CostDef.Mana)Price).Cost });
        context.Add(TypedCyclingFactory.CreateAbility(card, price, KeywordName, printed, definition: this));
    }
}

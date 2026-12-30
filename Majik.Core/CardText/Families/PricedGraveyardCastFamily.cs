using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 601.3, 118.8. A card may be cast from the graveyard by exiling cards in addition to its other costs.</summary>
public sealed class PricedGraveyardCastFamily() : WholeLineFamily(FamilyName, "CR 601.3", "CR 118.8", "CR 601.2h")
{
    public const string FamilyName = "priced-graveyard-cast";
    private const string Before = "You may cast this card from your graveyard by exiling ";
    private const string After = " from your graveyard in addition to paying its other costs.";

    protected override IReadOnlyList<string> RequiredWords { get; } = [Before, After];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || text.Length <= Before.Length + After.Length || !LineText.HasOneFace(card)
            || !text.StartsWith(Before, StringComparison.Ordinal)
            || !text.EndsWith(After, StringComparison.Ordinal)) return null;
        var noun = text[Before.Length..^After.Length];
        var reading = new LineReading(Name, noun);
        return PrintLine(reading) == text ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Price(reading) is { } price && price.Noun == reading.Parameters ? Before + price.Noun + After : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Price(reading) is { } price && price.Noun == reading.Parameters
            ? Seq.Of<AbilityDef>(new CastWayDef(Seq.Of<CostDef>(price), ZoneType.Graveyard)) : null;

    private static CostDef.ExileGraveyardCards? Price(LineReading reading) =>
        reading is { Family: FamilyName, Self: null, Rest: null }
            ? CastCostRows.ReadPart($"exile {reading.Parameters} from your graveyard") as CostDef.ExileGraveyardCards
            : null;
}

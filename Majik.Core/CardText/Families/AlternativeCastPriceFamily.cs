using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Whole printed alternative prices (CR 118.9), including spectacle (CR 702.137a) and pitch evoke (CR 702.74a).</summary>
public sealed class AlternativeCastPriceFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "alternative-cast-price";

    public AlternativeCastPriceFamily() : base(FamilyName, "CR 118.9", "CR 601.2b", "CR 601.2h") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348738901" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !(text.StartsWith("Spectacle {", StringComparison.Ordinal)
            || text.StartsWith("Evoke—Exile a ", StringComparison.Ordinal)
            || text.Contains(PrintedAlternativeCostParser.Phrase, StringComparison.Ordinal))) return null;
        var words = LineText.Bare(text);
        return ReadPrice(words) is { } price && price.Print() == words
            ? new LineReading(Name, words.Replace(',', '^')) : null;
    }

    protected override string? PrintLine(LineReading reading) => PriceOf(reading)?.Print();

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PriceOf(reading) is { } price ? Seq.Of<AbilityDef>(new AlternativeCastPriceDef(price)) : null;

    private PrintedAlternativeCostSpec? PriceOf(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null
            ? ReadPrice(reading.Parameters.Replace('^', ','))
            : null;

    public static PrintedAlternativeCostSpec? ReadPrice(string words) =>
        PrintedAlternativeCostParser.TryParseKeyword(words) ?? PrintedAlternativeCostParser.TryParse(words);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is AlternativeCastPriceDef { Price: var price }
            // Every part of the price comes back from the printed line.
            ? AbilitySourceCall.Needing(
                $"WithAbility(new AlternativeCastPriceDef(AlternativeCastPriceFamily.ReadPrice({DefinitionLiterals.Literal(price.Print())})!))",
                "Majik.Core.CardText.Families")
            : null;
}

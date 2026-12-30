using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>"[If condition, ]you may [cost] rather than pay this spell's mana cost." (CR 118.9): the line of
/// <see cref="PrintedAlternativeCostParser"/>, whose words are the only ones read.</summary>
public sealed class AlternativeCastPriceFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "alternative-cast-price";

    public AlternativeCastPriceFamily() : base(FamilyName, "CR 118.9", "CR 601.2b", "CR 601.2h") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348738901" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [" " + PrintedAlternativeCostParser.Phrase];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null) return null;
        var words = LineText.Bare(text);
        return PrintedAlternativeCostParser.TryParse(words) is { } price && price.Print() == words
            ? new LineReading(Name, words.Replace(',', '^')) : null;
    }

    protected override string? PrintLine(LineReading reading) => PriceOf(reading)?.Print();

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        PriceOf(reading) is { } price ? Seq.Of<AbilityDef>(new AlternativeCastPriceDef(price)) : null;

    private PrintedAlternativeCostSpec? PriceOf(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null
            ? PrintedAlternativeCostParser.TryParse(reading.Parameters.Replace('^', ','))
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is AlternativeCastPriceDef { Price: var price }
            // Every part of the price comes back from the printed line.
            ? AbilitySourceCall.Needing(
                $"WithAbility(new AlternativeCastPriceDef(PrintedAlternativeCostParser.TryParse({DefinitionLiterals.Literal(price.Print())})!))",
                "Majik.Core.Costs")
            : null;
}

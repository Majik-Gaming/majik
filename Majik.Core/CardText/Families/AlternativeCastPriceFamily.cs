using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Whole printed alternative prices (CR 118.9), the keyword prices of <see cref="TurnCastPrice"/>, "You may cast
/// this card from your graveyard using its blitz ability" (CR 702.152a, 702.185a) and "Dash costs you pay cost {2} less"
/// (CR 601.2f).</summary>
public sealed class AlternativeCastPriceFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "alternative-cast-price";

    public AlternativeCastPriceFamily() : base(FamilyName, "CR 118.9", "CR 601.2b", "CR 601.2h") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348738901" };

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !(TurnCastPrice.ReadKind(text) is not null
            || text.StartsWith(Graveyard, StringComparison.Ordinal)
            || text.Contains(Reduced, StringComparison.Ordinal)
            || text.Contains(PrintedAlternativeCostParser.Phrase, StringComparison.Ordinal))) return null;
        var words = LineText.Bare(text);
        // The reading keeps the printed words, so it prints the line it was read from.
        if (GraveyardKeyword(words) is not null || ReductionOf(words) is not null) return new LineReading(Name, words);
        return ReadPrice(words) is { } price && price.Print() == words
            ? new LineReading(Name, words.Replace(',', '^')) : null;
    }

    private const string Graveyard = "You may cast this card from your graveyard using its ";
    private const string Reduced = " costs you pay cost ";

    // The frame prints every part of the line, so a reading is the words themselves.
    private static CostModifierDef? ReductionOf(string words) => CostModifierFamily.ReadKeywordPrice(Closed(words));

    // A reminder taken out before the period leaves a space before it.
    private static string Closed(string words) =>
        words.EndsWith(" .", StringComparison.Ordinal) ? words[..^2] + "." : words;

    private static AlternativePriceKeyword? GraveyardKeyword(string words) => Closed(words) switch
    {
        Graveyard + "blitz ability." => AlternativePriceKeyword.Blitz,
        Graveyard + "warp ability." => AlternativePriceKeyword.Warp,
        _ => null,
    };

    protected override string? PrintLine(LineReading reading) =>
        GraveyardKeyword(reading.Parameters) is not null || ReductionOf(reading.Parameters) is not null
            ? reading.Parameters : PriceOf(reading)?.Print();

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        GraveyardKeyword(reading.Parameters) is { } keyword ? Seq.Of<AbilityDef>(new GraveyardKeywordCastDef(keyword))
        : ReductionOf(reading.Parameters) is { } reduction ? Seq.Of<AbilityDef>(reduction)
        : PriceOf(reading) is { } price ? Seq.Of<AbilityDef>(new AlternativeCastPriceDef(price)) : null;

    private PrintedAlternativeCostSpec? PriceOf(LineReading reading) =>
        reading.Family == Name && reading.Self is null && reading.Rest is null
            ? ReadPrice(reading.Parameters.Replace('^', ','))
            : null;

    public static PrintedAlternativeCostSpec? ReadPrice(string words) =>
        PrintedAlternativeCostParser.TryParseKeyword(words) ?? PrintedAlternativeCostParser.TryParse(words);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is GraveyardKeywordCastDef { Price: var keyword }
            ? AbilitySourceCall.Needing($"WithAbility(new GraveyardKeywordCastDef(AlternativePriceKeyword.{keyword}))",
                "Majik.Core.Cards", "Majik.Core.Definitions")
        : ability is CostModifierDef { PaidPrice: { } paid, Generic: var less }
            && ability.Equals(ReductionOf($"{paid}{Reduced}{{{less}}} less."))
            ? AbilitySourceCall.Needing(
                "WithAbility(new CostModifierDef(ModifierLifetime.Battlefield, AffectedCaster.Controller, CostCondition.Always,\n"
                + $"                CostOperation.Reduce, {less}) {{ PaidPrice = AlternativePriceKeyword.{paid} }})",
                "Majik.Core.Cards", "Majik.Core.Definitions")
        : ability is AlternativeCastPriceDef { Price: var price }
            // Every part of the price comes back from the printed line.
            ? AbilitySourceCall.Needing(
                $"WithAbility(new AlternativeCastPriceDef(AlternativeCastPriceFamily.ReadPrice({DefinitionLiterals.Literal(price.Print())})!))",
                "Majik.Core.CardText.Families")
            : null;
}

using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>A graveyard card grants a keyword to its owner's creatures while that player controls the stated land type.</summary>
public sealed class GraveyardCreatureKeywordGrantFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "graveyard-creature-keyword-grant";
    private const string Prefix = "As long as this card is in your graveyard and you control ";
    private const string Join = ", creatures you control have ";

    protected override IReadOnlyList<string> RequiredWords { get; } = [Prefix, Join];

    public GraveyardCreatureKeywordGrantFamily() : base(FamilyName, "CR 109.5", "CR 113.6b", "CR 305.6",
        "CR 611.3a", "CR 613.1f", "CR 702.10") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349190919" };

    protected override LineReading? ReadPrintedLine(PrintedLine line, CardEntity card, string text)
    {
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !text.EndsWith('.')
            || line.Face is not null || card.Faces.Count != 0 || !LineText.HasOneFace(card)
            || !LineText.IsA(card, "Creature")) return null;
        var at = text.IndexOf(Join, Prefix.Length, StringComparison.Ordinal);
        if (at < 0) return null;
        var landWithArticle = text[Prefix.Length..at];
        var land = landWithArticle[(landWithArticle.IndexOf(' ') + 1)..];
        var keyword = text[(at + Join.Length)..^1];
        var reading = new LineReading(Name, $"{SliceInfo.Lower(land)}-{keyword}");
        return PrintLine(reading) == text ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        Parse(reading) is { } grant
            ? $"{Prefix}{LineText.Article(grant.LandType.ToString())} {grant.LandType}{Join}{SliceInfo.Lower(grant.KeywordName)}."
            : null;

    private static GraveyardCreatureKeywordGrantDef? Parse(LineReading reading)
    {
        var at = reading.Parameters.IndexOf('-');
        return at > 0 && SubtypeNames.TryParse(SliceInfo.Sentence(reading.Parameters[..at]), out var land)
            && land is CardSubtype.Forest or CardSubtype.Island or CardSubtype.Mountain or CardSubtype.Plains or CardSubtype.Swamp
            && reading.Parameters[(at + 1)..] is { Length: > 0 } keyword
            && GrantedAbility.WorksFromItsMarker(SliceInfo.Sentence(keyword)) && keyword == SliceInfo.Lower(keyword)
            ? new(land, SliceInfo.Sentence(keyword)) : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Parse(reading) is { } grant ? Seq.Of<AbilityDef>(grant) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is GraveyardCreatureKeywordGrantDef grant
            && Parse(new(Name, $"{SliceInfo.Lower(grant.LandType.ToString())}-{SliceInfo.Lower(grant.KeywordName)}")) == grant
            ? AbilitySourceCall.Needing($"WithAbility(new GraveyardCreatureKeywordGrantDef(CardSubtype.{grant.LandType}, "
                + $"{DefinitionLiterals.Literal(grant.KeywordName)}))", "Majik.Core.Cards.Types")
            : null;
}

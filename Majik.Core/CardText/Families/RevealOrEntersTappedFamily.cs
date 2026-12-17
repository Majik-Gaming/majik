using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A printed line that is wholly "As this land enters, you may reveal a X or Y card from your hand. If you don't, this
/// land enters tapped.", X and Y two basic land types (CR 614.1c, 614.12, 701.20a). The parameter is "X or Y"; Self is
/// "land". A card of either type is any card with that subtype, basic or not (CR 205.3i, 305.6).
/// <para>Read only on a land of one face, as a paragraph of its own that stands under no mode, level or chapter. A
/// creature type, one type alone, "reveal or control" and a line with more words are not this family's.</para>
/// </summary>
public sealed class RevealOrEntersTappedFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string Land = "land";
    private const string Type = "Plains|Island|Swamp|Mountain|Forest";

    private static readonly Regex Shape = new(
        $@"^As this land enters, you may reveal an? (?<first>{Type}) or (?<second>{Type}) card from your hand\. "
        + @"If you don't, this land enters tapped\.\z", RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(
        $@"^(?<first>{Type}) or (?<second>{Type})\z", RegexOptions.CultureInvariant);

    public RevealOrEntersTappedFamily() : base("reveal-or-enters-tapped", "CR 614.1c", "CR 614.12", "CR 701.20a")
    {
        Info = Info with { Item = "Majik-Gaming/majik#4870" };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || !LineText.IsA(card, "Land")
            || Shape.Match(text) is not { Success: true } match
            || LineText.UnconditionalParagraph(card, text) is null)
        {
            return null;
        }

        var reading = new LineReading(Name, $"{match.Groups["first"].Value} or {match.Groups["second"].Value}", Land);
        return PrintLine(reading) == text ? reading : null;
    }

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: Land, Rest: null } && Types(reading.Parameters) is { } types
            ? $"As this land enters, you may reveal {RevealOrEntersTappedDef.Label(types)} from your hand. "
              + "If you don't, this land enters tapped."
            : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null : Land;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null
            : Seq.Of<AbilityDef>(new RevealOrEntersTappedDef(Types(reading.Parameters)!.Value));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is RevealOrEntersTappedDef { OrElse: null, AnyOf.Count: 2 } frame
        && Types($"{frame.AnyOf[0]} or {frame.AnyOf[1]}") is not null
            ? AbilitySourceCall.Needing(
                $"WithAbility(new RevealOrEntersTappedDef(Seq.Of(CardSubtype.{frame.AnyOf[0]}, CardSubtype.{frame.AnyOf[1]})))",
                "Majik.Core.Cards.Types")
            : null;

    // The two different basic land types of "X or Y", or null.
    private static Seq<CardSubtype>? Types(string parameters) =>
        Parameters.Match(parameters) is { Success: true } match
        && match.Groups["first"].Value != match.Groups["second"].Value
            ? Seq.Of(Enum.Parse<CardSubtype>(match.Groups["first"].Value),
                Enum.Parse<CardSubtype>(match.Groups["second"].Value))
            : null;
}

using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A printed line that is wholly "As this land enters, you may reveal a X or Y card from your hand. If you don't, this
/// land enters tapped.", X and Y two basic land types (CR 614.1c, 614.12, 701.20a); the same with one creature type; or
/// "... This land enters tapped unless you revealed a X card this way or you control a X." The parameter is "X or Y",
/// "X" or "X or control"; Self is "land". A card of a type is any card with that subtype (CR 205.3, 308.2).
/// <para>Read only on a land of one face, as a paragraph of its own that stands under no mode, level or chapter. A line
/// with more words is not this family's.</para>
/// </summary>
public sealed class RevealOrEntersTappedFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string Land = "land";
    private static readonly Regex Shape = new(
        $@"^As this land enters, you may reveal an? (?<first>{BasicLandWords.Pattern}) or (?<second>{BasicLandWords.Pattern}) card from your hand\. "
        + @"If you don't, this land enters tapped\.\z", RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(
        $@"^(?<first>{BasicLandWords.Pattern}) or (?<second>{BasicLandWords.Pattern})\z", RegexOptions.CultureInvariant);

    private const string OrControl = " or control";

    // One creature type, with "If you don't" or with "unless you revealed ... or you control one".
    private static readonly Regex Tribal = new(
        @"^As this land enters, you may reveal an? (?<type>[A-Z][a-z]+) card from your hand\. (?<rest>.+)\z",
        RegexOptions.CultureInvariant);

    public RevealOrEntersTappedFamily() : base("reveal-or-enters-tapped", "CR 614.1c", "CR 614.12", "CR 701.20a")
    {
        Info = Info with { Item = "Majik-Gaming/majik#4870" };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || !LineText.IsA(card, "Land")) return null;
        string parameters;
        if (Shape.Match(text) is { Success: true } match)
            parameters = $"{match.Groups["first"].Value} or {match.Groups["second"].Value}";
        else if (Tribal.Match(text) is { Success: true } one)
            parameters = one.Groups["type"].Value
                + (one.Groups["rest"].Value.StartsWith("This land", StringComparison.Ordinal) ? OrControl : "");
        else return null;

        var reading = new LineReading(Name, parameters, Land);
        return PrintLine(reading) == text ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading is not { Self: Land, Rest: null } || FrameOf(reading.Parameters) is not { } frame) return null;
        var reveal = $"As this land enters, you may reveal {RevealOrEntersTappedDef.Label(frame.AnyOf)} from your hand. ";
        return frame.OrElse is null ? reveal + "If you don't, this land enters tapped."
            : reveal + $"This land enters tapped unless you revealed {RevealOrEntersTappedDef.Label(frame.AnyOf)} this way "
              + $"or you control {LineText.Article(frame.AnyOf[0].ToString())} {frame.AnyOf[0]}.";
    }

    private static RevealOrEntersTappedDef? FrameOf(string parameters)
    {
        if (Types(parameters) is { } two) return new(two);
        var control = parameters.EndsWith(OrControl, StringComparison.Ordinal);
        var word = control ? parameters[..^OrControl.Length] : parameters;
        if (!Enum.TryParse<CardSubtype>(word, out var type) || type.ToString() != word
            || !Effects.CreatureTypes.IsCreatureType(type)) return null;
        return new(Seq.Of(type),
            control ? new PermanentsControlled(CountedControl.You, 1, ObjectFilter.Is(type)) : null);
    }

    protected override string? SelfOf(CardEntity? card) => card is null ? null : Land;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : Seq.Of<AbilityDef>(FrameOf(reading.Parameters)!);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not RevealOrEntersTappedDef frame) return null;
        if (frame is { OrElse: null, AnyOf.Count: 2 } && Types($"{frame.AnyOf[0]} or {frame.AnyOf[1]}") is not null)
            return AbilitySourceCall.Needing(
                $"WithAbility(new RevealOrEntersTappedDef(Seq.Of(CardSubtype.{frame.AnyOf[0]}, CardSubtype.{frame.AnyOf[1]})))",
                "Majik.Core.Cards.Types");
        if (frame.AnyOf.Count != 1) return null;
        var type = frame.AnyOf[0];
        if (FrameOf(frame.OrElse is null ? type.ToString() : type + OrControl) != frame) return null;
        var orElse = frame.OrElse is null ? ""
            : $", new PermanentsControlled(CountedControl.You, 1, ObjectFilter.Is(CardSubtype.{type}))";
        return AbilitySourceCall.Needing($"WithAbility(new RevealOrEntersTappedDef(Seq.Of(CardSubtype.{type}){orElse}))",
            "Majik.Core.Cards.Types", "Majik.Core.Effects", "Majik.Core.Targeting");
    }

    // The two different basic land types of "X or Y", or null.
    private static Seq<CardSubtype>? Types(string parameters) =>
        Parameters.Match(parameters) is { Success: true } match
        && match.Groups["first"].Value != match.Groups["second"].Value
            ? Seq.Of(Enum.Parse<CardSubtype>(match.Groups["first"].Value),
                Enum.Parse<CardSubtype>(match.Groups["second"].Value))
            : null;
}

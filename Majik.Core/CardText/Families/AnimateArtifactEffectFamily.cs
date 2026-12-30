using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>Fixed self-animation of an artifact or land until cleanup (CR 205.1b, 613.1d–g, 613.4b).</summary>
public sealed partial class AnimateArtifactEffectFamily : INodeFamily<EffectDef.AnimateSelf>
{
    internal const string Subject = "This artifact becomes ";
    internal const string LandSubject = "Until end of turn, this land becomes ";
    internal const string LandSubjectLast = "This land becomes ";
    internal const string LandRetention = ". It's still a land";
    private const string Duration = " until end of turn";
    private const string EveryType = "all creature types";
    private const string Color = "(?:white|blue|black|red|green)";

    [GeneratedRegex(
        @"\Aa (?<p>-?[0-9]+)/(?<t>[0-9]+) (?:(?<colors>" + Color
        + @"(?:(?:, | and |, and )" + Color + @")*) )?(?:(?<subtypes>[A-Z][a-z]+(?:[- ][A-Z][a-z]+)*) )?"
        + @"(?<artifact>artifact )?creature(?: with (?<keywords>[a-z, ]+))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    public string Id => "effect.animate-artifact";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.AnimateSelf);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 205.1b", "CR 400.7", "CR 611.2c", "CR 613.1d", "CR 613.1e", "CR 613.1f", "CR 613.4b", "CR 514.2"],
        Item = "Majik-Gaming/majik#6240",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.AnimateSelf? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        // CR 514.2: a land prints the duration before its subject or after its body; the order changes no rules.
        var (land, last, body) = Split(text);
        if (body is null || ReadBody(body, phrase, grammar) is not { } animation || (!land && !animation.Artifact))
            return null;

        // Only a land printing the duration last has a game, and it names no creature type beside them.
        if (animation.AllCreatureTypes && (!last || animation.Subtypes.Count != 0 || animation.Artifact)) return null;

        // CR 205.1b: "still a land" keeps every prior subtype, creature types too. Only the words
        // "[creature types] artifact creature" replace the creature types.
        var artifact = animation.Artifact;
        return new EffectDef.AnimateSelf(animation.Power, animation.Toughness, animation.Subtypes, animation.Colors,
            animation.Keywords, artifact ? Seq.Of(CardType.Artifact) : default,
            ReplaceCreatureSubtypes: artifact && animation.Subtypes.Count != 0, RetainedType: land ? CardType.Land : null,
            DurationLast: last, AllCreatureTypes: animation.AllCreatureTypes);
    }

    /// <summary>The words after "becomes": "a N/N [colors] [creature types] [artifact] creature [with keywords]".</summary>
    internal sealed record Body(int Power, int Toughness, Seq<ManaColor> Colors, Seq<CardSubtype> Subtypes,
        Seq<string> Keywords, bool Artifact, bool AllCreatureTypes);

    internal static Body? ReadBody(string body, Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(body) is not { Success: true } match) return null;
        if (!int.TryParse(match.Groups["p"].ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var power)
            || !int.TryParse(match.Groups["t"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var toughness))
            return null;

        var colorText = match.Groups["colors"].Value;
        var colors = colorText.Length == 0 ? [] : colorText.Replace(", and ", ", ", StringComparison.Ordinal)
            .Replace(" and ", ", ", StringComparison.Ordinal).Split(", ").Select(word => Enum.Parse<ManaColor>(word, ignoreCase: true)).ToArray();
        if (colors.Distinct().Count() != colors.Length || PrintList(colors.Select(ColorWord)) != colorText)
            return null;

        var subtypeText = match.Groups["subtypes"].Value;
        var subtypes = new List<CardSubtype>();
        foreach (var word in CreatureTypes.Subtypes(subtypeText))
        {
            if (CreatureTypes.ToSubtype(word) is not { } subtype || !CreatureTypes.IsCreatureType(subtype) || subtypes.Contains(subtype))
                return null;
            subtypes.Add(subtype);
        }
        if (string.Join(' ', subtypes.Select(SubtypeWord)) != subtypeText) return null;

        Seq<string> keywords = default;
        var listed = match.Groups["keywords"].Value;
        // CR 205.3m: "all creature types" stands last in the "with" list.
        var every = listed == EveryType || listed.EndsWith(" and " + EveryType, StringComparison.Ordinal);
        var plain = !every ? listed : listed == EveryType ? "" : listed[..^(EveryType.Length + " and ".Length)];
        if (match.Groups["keywords"].Success && plain.Length != 0)
        {
            if (EffectPhrases.Keywords(grammar, phrase, plain) is not { } read
                || read.Any(keyword => KeywordTriggers.Has(keyword.Name)
                    || !GrantedKeywordFamily.IsPlain(SliceInfo.Lower(keyword.Name)))
                || read.Distinct().Count() != read.Count)
                return null;
            keywords = new Seq<string>(read.Select(keyword => keyword.Name));
        }

        return new Body(power, toughness, Seq.Of(colors), new Seq<CardSubtype>(subtypes), keywords,
            match.Groups["artifact"].Success, every);
    }

    internal static string PrintBody(int power, int toughness, Seq<ManaColor> colors, Seq<CardSubtype> subtypes,
        Seq<string> keywords, bool artifact, bool allCreatureTypes)
    {
        var colorWords = colors.Count == 0 ? "" : PrintList(colors.Select(ColorWord)) + " ";
        var subtypeWords = subtypes.Count == 0 ? "" : string.Join(' ', subtypes.Select(SubtypeWord)) + " ";
        var listed = keywords.Select(SliceInfo.Lower);
        if (allCreatureTypes) listed = listed.Append(EveryType);
        var with = keywords.Count == 0 && !allCreatureTypes ? "" : " with " + PrintList(listed);
        return $"a {DefinitionLiterals.Number(power)}/{DefinitionLiterals.Number(toughness)} "
            + $"{colorWords}{subtypeWords}{(artifact ? "artifact " : "")}creature{with}";
    }

    private static (bool Land, bool DurationLast, string? Body) Split(string text)
    {
        if (text.StartsWith(LandSubject, StringComparison.Ordinal) && text.EndsWith(LandRetention, StringComparison.Ordinal))
            return (true, false, text[LandSubject.Length..^LandRetention.Length]);
        const string landEnd = Duration + LandRetention;
        if (text.StartsWith(LandSubjectLast, StringComparison.Ordinal) && text.EndsWith(landEnd, StringComparison.Ordinal))
            return (true, true, text[LandSubjectLast.Length..^landEnd.Length]);
        return text.StartsWith(Subject, StringComparison.Ordinal) && text.EndsWith(Duration, StringComparison.Ordinal)
            ? (false, false, text[Subject.Length..^Duration.Length]) : (false, false, null);
    }

    public string Render(EffectDef.AnimateSelf node, IRenderer renderer)
    {
        var body = PrintBody(node.Power, node.Toughness, node.Colors, node.Subtypes, node.Keywords,
            node.AddedTypes is [CardType.Artifact], node.AllCreatureTypes);
        if (node.RetainedType != CardType.Land) return Subject + body + Duration;
        return node.DurationLast ? LandSubjectLast + body + Duration + LandRetention : LandSubject + body + LandRetention;
    }

    private static string ColorWord(ManaColor color) => SliceInfo.Lower(color.ToString());

    private static string SubtypeWord(CardSubtype subtype) => SubtypeNames.Printed(subtype);

    private static string PrintList(IEnumerable<string> items)
    {
        var words = items.ToArray();
        return words.Length switch
        {
            0 => "",
            1 => words[0],
            2 => $"{words[0]} and {words[1]}",
            _ => $"{string.Join(", ", words[..^1])}, and {words[^1]}",
        };
    }
}

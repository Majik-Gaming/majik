using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// "{T}, Pay 1 life, Sacrifice this land: Search your library for an Island or Swamp card, put it onto the battlefield,
/// then shuffle." (CR 701.23, 305.6). The parameters are the two basic land types as printed: "Island or Swamp".
/// </summary>
public sealed class FetchLandFamily() : WholeLineFamily("fetch-land", "CR 701.23", "CR 305.6"), IAbilitySourceWriter
{
    private static readonly Regex Shape = new(
        $@"^\{{T\}}, Pay (?<life>[1-9][0-9]*) life, Sacrifice this land: Search your library for an? (?<first>{BasicLandWords.Pattern}) or (?<second>{BasicLandWords.Pattern}) card, put it onto the battlefield, then shuffle\.$",
        RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(
        $@"^(?:(?<life>[1-9][0-9]*);)?(?<first>{BasicLandWords.Pattern}) or (?<second>{BasicLandWords.Pattern})$",
        RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        ReadParts(Shape.Match(text)) is { } parts ? Reading(parts.Life, parts.First, parts.Second) : null;

    protected override string? PrintLine(LineReading reading) => ReadParts(Parameters.Match(reading.Parameters)) is { } parts
        ? $"{{T}}, Pay {DefinitionLiterals.Number(parts.Life)} life, Sacrifice this land: Search your library for {LineText.Article(parts.First)} {parts.First} or {parts.Second} card, put it onto the battlefield, then shuffle."
        : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading is { Self: null, Rest: null } && TryRender(reading) is not null
            && ReadParts(Parameters.Match(reading.Parameters)) is { } parts
            ? Seq.Of<AbilityDef>(Frame(parts.Life, parts.First, parts.Second))
            : null;

    private static (int Life, string First, string Second)? ReadParts(Match match)
    {
        if (!match.Success) return null;
        var first = match.Groups["first"].Value;
        var second = match.Groups["second"].Value;
        if (first == second) return null;
        var life = 1;
        var printed = match.Groups["life"];
        return !printed.Success || int.TryParse(printed.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out life)
            ? (life, first, second) : null;
    }

    // The existing one-life citations name only the two types.
    private LineReading Reading(int life, string first, string second) => new(Name,
        life == 1 ? $"{first} or {second}" : $"{DefinitionLiterals.Number(life)};{first} or {second}");

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && ReadingOf(frame) is not null ? LandSearchSource.Write(frame, cardName) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && ReadingOf(frame) is { } reading ? PrintLine(reading) : null;

    // Rules 701.23b and 701.24a: the shared search shuffles after the pick, even when it finds nothing.
    private static ActivatedAbilityDef Frame(int life, string first, string second) => new(
        Seq.Of<CostDef>(new CostDef.TapSelf(), new CostDef.Life(life), CostDef.SacrificeSelf.ThisLand), default,
        new EffectDef.SearchForLands(LandQuality.Of(false,
            [Enum.Parse<CardSubtype>(first), Enum.Parse<CardSubtype>(second)]),
            FoundLandsGo.OntoTheBattlefield)
        {
            FetchLandPresentation = true,
        }, TimingDef.AnyTime);

    private LineReading? ReadingOf(ActivatedAbilityDef frame)
    {
        if (frame.Costs is not [CostDef.TapSelf, CostDef.Life { Amount: > 0 } life, CostDef.SacrificeSelf]
            || frame.Effect is not EffectDef.SearchForLands { FetchLandPresentation: true, Finds: var finds }
            || LandQuality.Words(finds) is not { } words) return null;
        var types = words[..^" card".Length];
        return ReadParts(Parameters.Match(types)) is { } parts && Frame(life.Amount, parts.First, parts.Second) == frame
            ? Reading(life.Amount, parts.First, parts.Second)
            : null;
    }
}

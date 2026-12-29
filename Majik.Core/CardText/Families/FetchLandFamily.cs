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
        $@"^\{{T\}}, Pay 1 life, Sacrifice this land: Search your library for an? ({BasicLandWords.Pattern}) or ({BasicLandWords.Pattern}) card, put it onto the battlefield, then shuffle\.$",
        RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new($@"^({BasicLandWords.Pattern}) or ({BasicLandWords.Pattern})$", RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Shape.Match(text) is { Success: true } m && m.Groups[1].Value != m.Groups[2].Value
            ? new LineReading(Name, $"{m.Groups[1].Value} or {m.Groups[2].Value}")
            : null;

    protected override string? PrintLine(LineReading reading) =>
        Parameters.Match(reading.Parameters) is { Success: true } m && m.Groups[1].Value != m.Groups[2].Value
            ? $"{{T}}, Pay 1 life, Sacrifice this land: Search your library for {LineText.Article(m.Groups[1].Value)} {m.Groups[1].Value} or {m.Groups[2].Value} card, put it onto the battlefield, then shuffle."
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading is { Self: null, Rest: null } && TryRender(reading) is not null
            ? Seq.Of<AbilityDef>(Frame(Parameters.Match(reading.Parameters)))
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && ReadingOf(frame) is not null ? LandSearchSource.Write(frame, cardName) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && ReadingOf(frame) is { } reading ? PrintLine(reading) : null;

    // Rules 701.23b and 701.24a: the shared search shuffles after the pick, even when it finds nothing.
    private static ActivatedAbilityDef Frame(Match types) => new(
        Seq.Of<CostDef>(new CostDef.TapSelf(), new CostDef.Life(1), CostDef.SacrificeSelf.ThisLand), default,
        new EffectDef.SearchForLands(LandQuality.Of(false,
            [Enum.Parse<CardSubtype>(types.Groups[1].Value), Enum.Parse<CardSubtype>(types.Groups[2].Value)]),
            FoundLandsGo.OntoTheBattlefield)
        {
            PromptLabel = "land card",
            ShuffleReason = "fetch-land",
            StackDescription = $"search library for {types.Groups[1].Value} or {types.Groups[2].Value} and put onto battlefield",
        }, TimingDef.AnyTime);

    private LineReading? ReadingOf(ActivatedAbilityDef frame)
    {
        if (frame.Effect is not EffectDef.SearchForLands { Finds: var finds }
            || LandQuality.Words(finds) is not { } words) return null;
        var types = words[..^" card".Length];
        return Parameters.Match(types) is { Success: true } match && Frame(match) == frame
            ? new LineReading(Name, types)
            : null;
    }
}

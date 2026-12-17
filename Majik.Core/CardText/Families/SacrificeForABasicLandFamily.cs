using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then
/// shuffle." with an optional "{1}, " before {T} (CR 701.23, 305.6). The parameters are the generic cost and where
/// the land goes: "0;tapped", "1;tapped". The definition form is <see cref="EffectDef.SearchForLands"/> (#6431).
/// </summary>
public sealed class SacrificeForABasicLandFamily() : WholeLineFamily("sacrifice-for-a-basic-land", "CR 701.23", "CR 305.6"),
    IAbilitySourceWriter
{
    private static readonly Regex Shape = new(
        @"^(?:\{([1-9])\}, )?\{T\}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle\.$",
        RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(@"^([0-9]);tapped$", RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Shape.Match(text) is { Success: true } m ? new LineReading(Name, (m.Groups[1].Success ? m.Groups[1].Value : "0") + ";tapped") : null;

    protected override string? PrintLine(LineReading reading) =>
        Parameters.Match(reading.Parameters) is { Success: true } m
            ? (m.Groups[1].Value == "0" ? "" : $"{{{m.Groups[1].Value}}}, ")
                + "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle."
            : null;
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Parameters.Match(reading.Parameters) is { Success: true } m
            ? Seq.Of<AbilityDef>(Frame(int.Parse(m.Groups[1].ValueSpan, System.Globalization.CultureInfo.InvariantCulture)))
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is ActivatedAbilityDef frame && GenericOf(frame) is not null ? LandSearchSource.Write(frame, cardName) : null;

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) =>
        ability is ActivatedAbilityDef frame && GenericOf(frame) is { } generic
            ? PrintLine(new LineReading(Name, $"{generic};tapped"))
            : null;

    // The frame of the line with that generic mana before {T}; 0 is no mana.
    private static ActivatedAbilityDef Frame(int generic)
    {
        var costs = new List<CostDef>(3);
        if (generic > 0) costs.Add(new CostDef.Mana($"{{{generic}}}"));
        costs.Add(new CostDef.TapSelf());
        costs.Add(CostDef.SacrificeSelf.ThisLand);
        return new ActivatedAbilityDef(new Seq<CostDef>(costs), Seq<Targeting.TargetSpec>.Empty,
            new EffectDef.SearchForLands(LandQuality.Of(basic: true, []), FoundLandsGo.OntoTheBattlefieldTapped),
            TimingDef.AnyTime);
    }

    // The generic mana of a frame the family defines, or null: the whole frame is compared, never a part of it.
    private static int? GenericOf(ActivatedAbilityDef frame)
    {
        for (var generic = 0; generic <= 9; generic++)
            if (frame == Frame(generic)) return generic;
        return null;
    }
}

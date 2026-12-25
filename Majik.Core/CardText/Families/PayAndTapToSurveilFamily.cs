using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Effects;
using Majik.Core.Keywords;

namespace Majik.Core.CardText;

/// <summary>
/// A land's "{2}{R}{W}, {T}: Surveil 1." (CR 701.46). The parameters are the cost's symbols and the number of cards:
/// "2RW;1". Only a number of cards the surveil family's proof covers is read.
/// </summary>
public sealed class PayAndTapToSurveilFamily() : WholeLineFamily("pay-and-tap-to-surveil", "CR 701.46", "CR 605")
{
    private static readonly Regex Shape = new(@"^((?:\{(?:[0-9]|[WUBRG])\})+), \{T\}: Surveil ([1-9][0-9]?)\.$", RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(@"^([0-9WUBRG]+);([1-9][0-9]?)$", RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Matched(text, card) is { } m ? new LineReading(Name, LineText.Letters(m.Groups[1].Value) + ";" + m.Groups[2].Value) : null;

    /// <summary>Whether this family claims these words on this card, wherever they stand on it.</summary>
    internal static bool Claims(CardEntity card, string text) => Matched(text, card) is not null;

    private static Match? Matched(string text, CardEntity? card) =>
        card is not null && LineText.BeforeDash(card.TypeLine).Contains("Land", StringComparison.Ordinal)
        && Shape.Match(text) is { Success: true } m
        && int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) <= KeywordActionFamilies.Get(KeywordActionFamilies.Surveil).MaxAmount
            ? m : null;

    protected override string? PrintLine(LineReading reading) =>
        Parameters.Match(reading.Parameters) is { Success: true } m
        && int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) <= KeywordActionFamilies.Get(KeywordActionFamilies.Surveil).MaxAmount
            ? $"{LineText.Symbols(m.Groups[1].Value)}, {{T}}: Surveil {m.Groups[2].Value}."
            : null;

    /// <summary>The shared activated frame of the line (CR 602.2): the mana and {T}, then surveil N as it resolves (CR
    /// 701.25). <see cref="Families.SimpleActivationFamily"/> writes and prints that frame, so this family has no writer:
    /// a second one for the same record is refused.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Self is null && reading.Rest is null && TryRender(reading) is not null
        && Parameters.Match(reading.Parameters) is { Success: true } m
            ? Seq.Of<AbilityDef>(new ActivatedAbilityDef(
                Seq.Of<CostDef>(new CostDef.Mana(LineText.Symbols(m.Groups[1].Value)), new CostDef.TapSelf()), default,
                new EffectDef.LibraryLook(LibraryOperation.Surveil,
                    new QuantityDef.Fixed(int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))),
                TimingDef.AnyTime))
            : null;
}

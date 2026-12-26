using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// "{T}: Add {R} or {W}. This land doesn't untap during your next untap step." (CR 605, 502.3): a mana ability that holds
/// its own land. The parameters are the two colours, "R or W".
/// </summary>
public sealed class TapForManaAndHoldFamily() : WholeLineFamily("tap-for-mana-and-hold", "CR 502.3", "CR 605"),
    IAbilitySourceWriter
{
    private static readonly Regex Shape = new(
        @"^\{T\}: Add \{([WUBRG])\} or \{([WUBRG])\}\. This land doesn't untap during your next untap step\.\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(@"^([WUBRG]) or ([WUBRG])\z", RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text.EndsWith(" your next untap step.", StringComparison.Ordinal) && Shape.Match(text) is { Success: true } m && m.Groups[1].Value != m.Groups[2].Value
            && (card is null || LineText.IsA(card, "Land"))
            ? new LineReading(Name, $"{m.Groups[1].Value} or {m.Groups[2].Value}")
            : null;

    protected override string? PrintLine(LineReading reading) =>
        Parameters.Match(reading.Parameters) is { Success: true } m && m.Groups[1].Value != m.Groups[2].Value
            ? $"{{T}}: Add {{{m.Groups[1].Value}}} or {{{m.Groups[2].Value}}}. This land doesn't untap during your next untap step."
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading.Rest is not null || TryRender(reading) is null) return null;
        var colors = reading.Parameters.Split(" or ");
        return Seq.Of<AbilityDef>(new TapManaDef(Seq.Of(LineText.Symbols(colors[0]), LineText.Symbols(colors[1])),
            HoldsSource: true));
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { HoldsSource: true } tap || tap.Outputs.Count != 2) return null;
        var reading = new LineReading(Name, $"{LineText.Letters(tap.Outputs[0])} or {LineText.Letters(tap.Outputs[1])}");
        return Define(reading) is { } defined && tap.Equals(defined[0])
            ? new AbilitySourceCall(
                $"WithAbility(new TapManaDef(Seq.Of({DefinitionLiterals.Literal(tap.Outputs[0])}, "
                + $"{DefinitionLiterals.Literal(tap.Outputs[1])}), HoldsSource: true))")
            : null;
    }
}

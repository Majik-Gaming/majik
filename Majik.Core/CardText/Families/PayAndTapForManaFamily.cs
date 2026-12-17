using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// "{1}, {T}: Add {U}{B}." or "{1}, {T}: Add one mana of any color." (CR 605, 106.1): the one-generic filter ability.
/// The parameters are the generic cost, then the mana: "1;UB", "1;any color".
/// </summary>
public sealed class PayAndTapForManaFamily() : WholeLineFamily("pay-and-tap-for-mana", "CR 605", "CR 106.1"), IAbilitySourceWriter
{
    /// <summary>The line of #4999: one mana of a colour chosen as the ability is activated.</summary>
    public const string AnyColorLine = "{1}, {T}: Add one mana of any color.";

    public const string AnyColor = "any color";

    private static readonly Regex Shape = new(@"^\{1\}, \{T\}: Add ((?:\{[WUBRGC]\}){1,3})\.\z", RegexOptions.CultureInvariant);

    private static readonly Regex Mana = new(@"^1;([WUBRGC]{1,3})\z", RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        text == AnyColorLine ? new LineReading(Name, "1;" + AnyColor)
        : Shape.Match(text) is { Success: true } m ? new LineReading(Name, "1;" + LineText.Letters(m.Groups[1].Value))
        : null;

    protected override string? PrintLine(LineReading reading) =>
        reading.Parameters == "1;" + AnyColor ? AnyColorLine
        : Mana.Match(reading.Parameters) is { Success: true } m ? $"{{1}}, {{T}}: Add {LineText.Symbols(m.Groups[1].Value)}."
        : null;

    /// <summary>One <see cref="TapManaDef"/> for the line, with its price of one generic mana (CR 602.1): the five colours
    /// are five choices, and printed mana symbols are one bundle made whole (CR 106.1).</summary>
    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading.Self is not null || reading.Rest is not null || TryRender(reading) is null) return null;
        var mana = reading.Parameters["1;".Length..];
        var outputs = mana == AnyColor ? TapForManaFamily.AnyColor : [mana];
        return Seq.Of<AbilityDef>(new TapManaDef(new Seq<string>(outputs.Select(LineText.Symbols)), new CostDef.Mana("{1}")));
    }

    /// <summary>The record <see cref="Define"/> makes of its own outputs, and nothing else: another price, no price or
    /// another list of outputs is another shape.</summary>
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { Price: { } price, DamageToController: 0 } tap) return null;
        var options = tap.Outputs.Select(LineText.Letters).ToList();
        var mana = options.SequenceEqual(TapForManaFamily.AnyColor) ? AnyColor : string.Join(" or ", options);
        return Define(new LineReading(Name, "1;" + mana)) is { } defined && tap.Equals(defined[0])
            ? new AbilitySourceCall(
                $"WithAbility(new TapManaDef(Seq.Of({string.Join(", ", tap.Outputs.Select(DefinitionLiterals.Literal))}), "
                + $"new CostDef.Mana({DefinitionLiterals.Literal(price.Cost)})))")
            : null;
    }
}

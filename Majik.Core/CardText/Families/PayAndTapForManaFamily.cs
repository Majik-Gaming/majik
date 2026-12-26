using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// "{1}, {T}: Add {U}{B}." or "{1}, {T}: Add one mana of any color." (CR 605, 106.1): the one-generic filter ability.
/// The parameters are the generic cost, then the mana: "1;UB", "1;any color". "Two mana in any combination of colors.
/// Spend this mana only to cast Dragon spells or activate abilities of Dragons." (CR 106.4) is "1;any two colors;Dragon".
/// </summary>
public sealed class PayAndTapForManaFamily() : WholeLineFamily("pay-and-tap-for-mana", "CR 605", "CR 106.1"), IAbilitySourceWriter
{
    /// <summary>The line of #4999: one mana of a colour chosen as the ability is activated.</summary>
    public const string AnyColorLine = "{1}, {T}: Add one mana of any color.";

    public const string AnyColor = "any color";

    /// <summary>Two mana in any combination, spent on Dragon spells and abilities of Dragons.</summary>
    public const string DragonPairs = "1;" + AnyTwo + "Dragon";

    private const string AnyTwo = "any two colors;";

    private const string PairsHead = "{1}, {T}: Add two mana in any combination of colors. Spend this mana only to cast ";

    private static readonly Regex PairsShape = new(
        @"^" + Regex.Escape(PairsHead) + @"(?<type>[A-Z][a-z]+) spells or activate abilities of \k<type>s\.\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex Shape = new(@"^\{1\}, \{T\}: Add ((?:\{[WUBRGC]\}){1,3})\.\z", RegexOptions.CultureInvariant);

    private static readonly Regex Mana = new(@"^1;([WUBRGC]{1,3})\z", RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        PairsShape.Match(text) is { Success: true } pairs && SubtypeOf(pairs.Groups["type"].Value) is { } subtype
            ? new LineReading(Name, "1;" + AnyTwo + subtype)
        : text == AnyColorLine ? new LineReading(Name, "1;" + AnyColor)
        : Shape.Match(text) is { Success: true } m ? new LineReading(Name, "1;" + LineText.Letters(m.Groups[1].Value))
        : null;

    private static CardSubtype? SubtypeOf(string name) =>
        Enum.TryParse<CardSubtype>(name, out var subtype) && subtype.ToString() == name
            && CreatureTypes.IsCreatureType(subtype) ? subtype : null;

    private static CardSubtype? PairsSubtype(string parameters) =>
        parameters.StartsWith("1;" + AnyTwo, StringComparison.Ordinal) ? SubtypeOf(parameters[("1;" + AnyTwo).Length..]) : null;

    protected override string? PrintLine(LineReading reading) =>
        PairsSubtype(reading.Parameters) is { } subtype ? $"{PairsHead}{subtype} spells or activate abilities of {subtype}s."
        : reading.Parameters == "1;" + AnyColor ? AnyColorLine
        : Mana.Match(reading.Parameters) is { Success: true } m ? $"{{1}}, {{T}}: Add {LineText.Symbols(m.Groups[1].Value)}."
        : null;

    /// <summary>One <see cref="TapManaDef"/> for the line, with its price of one generic mana (CR 602.1): the five colours
    /// are five choices, and printed mana symbols are one bundle made whole (CR 106.1).</summary>
    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading.Self is not null || reading.Rest is not null || TryRender(reading) is null) return null;
        if (PairsSubtype(reading.Parameters) is { } subtype)
        {
            var filter = new CostSpellFilter.Subtype(subtype);
            return Seq.Of<AbilityDef>(new TapManaDef(
                new Seq<string>(TapForManaFamily.AnyTwoColors.Select(LineText.Symbols)), new CostDef.Mana("{1}"),
                SpendOnly: new SpendOnlyDef(filter, filter)));
        }

        var mana = reading.Parameters["1;".Length..];
        var outputs = mana == AnyColor ? TapForManaFamily.AnyColor : [mana];
        return Seq.Of<AbilityDef>(new TapManaDef(new Seq<string>(outputs.Select(LineText.Symbols)), new CostDef.Mana("{1}")));
    }

    /// <summary>The record <see cref="Define"/> makes of its own outputs, and nothing else: another price, no price or
    /// another list of outputs is another shape.</summary>
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { Price: { } price, DamageToController: 0, HoldsSource: false } tap) return null;
        var options = tap.Outputs.Select(LineText.Letters).ToList();
        if (tap.SpendOnly is { AbilitiesOf: CostSpellFilter.Subtype(var subtype) })
        {
            var written = $"new CostSpellFilter.Subtype(CardSubtype.{subtype})";
            return Define(new LineReading(Name, "1;" + AnyTwo + subtype)) is { } pairs && tap.Equals(pairs[0])
                ? AbilitySourceCall.Needing(
                    $"WithAbility(new TapManaDef(Seq.Of({string.Join(", ", tap.Outputs.Select(DefinitionLiterals.Literal))}), "
                    + $"new CostDef.Mana({DefinitionLiterals.Literal(price.Cost)}), "
                    + $"SpendOnly: new SpendOnlyDef({written}, {written})))",
                    "Majik.Core.Cards.Types")
                : null;
        }

        var mana = options.SequenceEqual(TapForManaFamily.AnyColor) ? AnyColor : string.Join(" or ", options);
        return Define(new LineReading(Name, "1;" + mana)) is { } defined && tap.Equals(defined[0])
            ? new AbilitySourceCall(
                $"WithAbility(new TapManaDef(Seq.Of({string.Join(", ", tap.Outputs.Select(DefinitionLiterals.Literal))}), "
                + $"new CostDef.Mana({DefinitionLiterals.Literal(price.Cost)})))")
            : null;
    }
}

using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A printed line that is wholly "{T}: Add [mana]." (CR 605.1a): one colour, a choice of two to five colours, more than
/// one mana of fixed colours, one mana of any color, or two to nine mana of any one color. The parameters are the mana as
/// the citation names it: "G", "B or G or U", "CC", "any color", "3 of any one color". A line with another cost
/// ("{1}, {T}: Add {U}{B}."), a rider ("… This land deals 1 damage to you.", "Spend this mana only …", "Activate only
/// if …") or a counted amount ("X mana of any one color", "for each") is not this family's.
/// </summary>
public sealed class TapForManaFamily : WholeLineFamily, IAbilitySourceWriter
{
    /// <summary>One or more fixed mana, all made by one activation: "{G}", "{C}{C}", "{W}{U}".</summary>
    public const string FixedMana = "fixed mana";

    /// <summary>A choice of two to five mana, one made by each activation: "{B} or {G}", "{B}, {G}, or {U}".</summary>
    public const string ChoiceOfColours = "a choice of colours";

    /// <summary>"One mana of any color": the five colours, one made by each activation.</summary>
    public const string AnyColorMana = "any color";

    /// <summary>"Two to nine mana of any one color": the five colours, the same amount of one colour made by each
    /// activation (CR 106.4). The colour is chosen once for all of it, never one by one.</summary>
    public const string AnyOneColorMana = "any one color";

    public TapForManaFamily() : base("tap-for-mana", "CR 605.1a", "CR 106.4") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6516",
        Form = ProofForm.Scenarios,
        Partitions = [FixedMana, ChoiceOfColours, AnyColorMana, AnyOneColorMana],
        Exclusions =
        [
            new ScenarioExclusion(Scenario.LastKnownInformation,
                "CR 605.3b: a mana ability resolves immediately after it is activated, so its source cannot leave or change before it resolves"),
        ],
    };

    private const string Symbol = @"\{[WUBRGC]\}";

    /// <summary>The amounts "N mana of any one color" is printed with, by the number of mana: two to nine. One is "one
    /// mana of any color" (<see cref="AnyColorMana"/>), and "X" is a counted amount, not this family's.</summary>
    private static readonly string[] AmountWords = ["two", "three", "four", "five", "six", "seven", "eight", "nine"];

    private static readonly Regex Shape = new(
        @"^\{T\}: Add (?:(?<fixed>(?:" + Symbol + @")+)"
        + @"|(?<list>" + Symbol + @" or " + Symbol + @"|" + Symbol + @"(?:, " + Symbol + @"){1,3}, or " + Symbol + @")"
        + @"|(?<any>one mana of any color)"
        + @"|(?<amount>" + string.Join("|", AmountWords) + @") mana of any one color)\.\z",
        RegexOptions.CultureInvariant);

    private static readonly Regex Fixed = new(@"^[WUBRGC]+\z", RegexOptions.CultureInvariant);

    private static readonly Regex Choice = new(@"^[WUBRGC](?: or [WUBRGC]){1,4}\z", RegexOptions.CultureInvariant);

    private static readonly Regex AnyOne = new(@"^(?<n>[2-9]) of any one color\z", RegexOptions.CultureInvariant);

    /// <summary>The five colours "one mana of any color" offers.</summary>
    public static readonly IReadOnlyList<string> AnyColor = ["W", "U", "B", "R", "G"];

    /// <summary>The partition of a reading (<see cref="FamilyInfo.Partitions"/>): what one activation makes. Empty for
    /// parameters the family does not read.</summary>
    public static string PartitionOf(LineReading reading) =>
        reading.Parameters == "any color" ? AnyColorMana
        : AnyOne.IsMatch(reading.Parameters) ? AnyOneColorMana
        : Choice.IsMatch(reading.Parameters) ? ChoiceOfColours
        : Fixed.IsMatch(reading.Parameters) ? FixedMana
        : "";

    /// <summary>The mana of each choice the parameters print, as a mana string: "G"; "B", "G", "U"; "CC"; the five
    /// colours for "any color"; the five colours, each as many times over, for "3 of any one color". Empty for
    /// parameters the family does not read.</summary>
    public static IReadOnlyList<string> OptionsOf(string parameters) =>
        parameters == "any color" ? AnyColor
        : AnyOne.Match(parameters) is { Success: true } any ? [.. AnyColor.Select(c => new string(c[0], int.Parse(any.Groups["n"].Value)))]
        : Choice.IsMatch(parameters) ? parameters.Split(" or ")
        : Fixed.IsMatch(parameters) ? [parameters]
        : [];

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (Shape.Match(text) is not { Success: true } m) return null;
        if (m.Groups["any"].Success) return new LineReading(Name, "any color");
        if (m.Groups["amount"].Success) return new LineReading(Name, $"{Array.IndexOf(AmountWords, m.Groups["amount"].Value) + 2} of any one color");
        if (m.Groups["fixed"].Success) return new LineReading(Name, LineText.Letters(m.Groups["fixed"].Value));
        var options = Regex.Matches(m.Groups["list"].Value, Symbol).Select(g => LineText.Letters(g.Value)).ToList();
        // The same colour twice is no choice the rules know, and the five colours in their order are "any color".
        return options.Distinct().Count() == options.Count && !options.SequenceEqual(AnyColor) ? new LineReading(Name, string.Join(" or ", options)) : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        var p = reading.Parameters;
        if (p == "any color") return "{T}: Add one mana of any color.";
        if (AnyOne.Match(p) is { Success: true } any) return $"{{T}}: Add {AmountWords[int.Parse(any.Groups["n"].Value) - 2]} mana of any one color.";
        if (Fixed.IsMatch(p)) return $"{{T}}: Add {LineText.Symbols(p)}.";
        if (!Choice.IsMatch(p)) return null;
        var options = p.Split(" or ");
        if (options.Distinct().Count() != options.Length || options.SequenceEqual(AnyColor)) return null;
        var symbols = options.Select(LineText.Symbols).ToList();
        return options.Length == 2 ? $"{{T}}: Add {symbols[0]} or {symbols[1]}." : $"{{T}}: Add {string.Join(", ", symbols[..^1])}, or {symbols[^1]}.";
    }

    /// <summary>One <see cref="TapManaDef"/> for the line: its outputs are the choices in printed order, each the mana one
    /// activation makes.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Self is not null || reading.Rest is not null || TryRender(reading) is null ? null : Seq.Of<AbilityDef>(
            new TapManaDef(new Seq<string>(OptionsOf(reading.Parameters).Select(LineText.Symbols))));

    /// <summary>The record <see cref="Define"/> makes of its own outputs, and nothing else: a record with any other list
    /// of outputs, or with more to it than the outputs, is another shape.</summary>
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { Price: null, DamageToController: 0 } tap) return null;
        var options = tap.Outputs.Select(LineText.Letters).ToList();
        var parameters = options.SequenceEqual(AnyColor) ? "any color"
            : AmountOfAnyOneColor(options) is { } amount ? $"{amount} of any one color"
            : string.Join(" or ", options);
        return Define(new LineReading(Name, parameters)) is { } defined && tap.Equals(defined[0])
            ? new AbilitySourceCall(
                $"WithAbility(new TapManaDef(Seq.Of({string.Join(", ", tap.Outputs.Select(DefinitionLiterals.Literal))})))")
            : null;
    }

    /// <summary>The amount of "N mana of any one color" when <paramref name="options"/> are the five colours each made N
    /// times over, in that order; null for any other list.</summary>
    private static int? AmountOfAnyOneColor(IReadOnlyList<string> options)
    {
        var amount = options.Count == AnyColor.Count ? options[0].Length : 0;
        return amount is >= 2 and <= 9 && options.SequenceEqual(AnyColor.Select(c => new string(c[0], amount))) ? amount : null;
    }
}

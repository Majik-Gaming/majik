using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;

namespace Majik.Core.CardText;

/// <summary>
/// A printed line that is wholly "{T}: Add [mana]." (CR 605.1a): one colour, a choice of two to five colours, more than
/// one mana of fixed colours, one mana of any color, or two to nine mana of any one color. The parameters are the mana as
/// the citation names it: "G", "B or G or U", "CC", "any color", "3 of any one color". A line with another cost
/// ("{1}, {T}: Add {U}{B}."), a damage rider, or an activation condition is another shape.
/// A chosen color can also add a counted amount supported during payment (CR 508.6, 605.3b, 608.2h, 903.3d).
/// "Add X mana of any one color, where X is ..." binds to the counted frame, in one color for the whole amount (CR 106.1a).
/// Each other printed mana ability of the card is its own frame with its own {T} (CR 602.1).
/// One mana of any color may carry a restriction to casting a creature spell of a fixed named type (CR 106.4).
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

    /// <summary>All mana of the chosen color, counted as the ability resolves.</summary>
    public const string CountedColorMana = "counted mana of one color";

    private const string CountedHead = "{T}: Choose a color. Add an amount of mana of that color equal to ";
    private const string VariableHead = "{T}: Add X mana of any one color, where X is ";
    private const string BattlefrontSuffix = ";" + LineText.Battlefront;

    /// <summary>One mana of any color restricted to casting a creature spell of a named creature type.</summary>
    public const string CreatureSpellMana = "any color for a named creature type";

    private const string RestrictedParameters = "any color;";
    private const string RestrictedHead = "{T}: Add one mana of any color. Spend this mana only to cast ";

    public TapForManaFamily() : base("tap-for-mana", "CR 605.1a", "CR 106.4") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6516",
        Form = ProofForm.Scenarios,
        Partitions = [FixedMana, ChoiceOfColours, AnyColorMana, AnyOneColorMana, CountedColorMana, CreatureSpellMana],
        Exclusions = [.. new[] { FixedMana, ChoiceOfColours, AnyColorMana, AnyOneColorMana, CountedColorMana }
            .Select(partition => new ScenarioExclusion(Scenario.LastKnownInformation,
                "CR 605.3b: unrestricted mana is made immediately and does not read its source when spent", partition))],
    };

    private const string Symbol = @"\{[WUBRGC]\}";

    /// <summary>The amounts "N mana of any one color" is printed with, by the number of mana: two to nine. One is "one
    /// mana of any color" (<see cref="AnyColorMana"/>), and a counted amount has its own wording.</summary>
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

    /// <summary>The fifteen results of "two mana in any combination of colors", in WUBRG order: each made whole by one
    /// activation (CR 106.1, 605.3b).</summary>
    public static readonly IReadOnlyList<string> AnyTwoColors =
        [.. AnyColor.SelectMany((first, i) => AnyColor.Skip(i).Select(second => first + second))];

    /// <summary>The partition of a reading (<see cref="FamilyInfo.Partitions"/>): what one activation makes. Empty for
    /// parameters the family does not read.</summary>
    public static string PartitionOf(LineReading reading) =>
        reading.Parameters == "any color" ? AnyColorMana
        : ReadCount(reading.Parameters) is not null ? CountedColorMana
        : RestrictedSubtype(reading.Parameters) is not null ? CreatureSpellMana
        : AnyOne.IsMatch(reading.Parameters) ? AnyOneColorMana
        : Choice.IsMatch(reading.Parameters) ? ChoiceOfColours
        : Fixed.IsMatch(reading.Parameters) ? FixedMana
        : "";

    /// <summary>The mana of each choice the parameters print, as a mana string: "G"; "B", "G", "U"; "CC"; the five
    /// colours for "any color"; the five colours, each as many times over, for "3 of any one color". Empty for
    /// parameters the family does not read.</summary>
    public static IReadOnlyList<string> OptionsOf(string parameters) =>
        parameters == "any color" || RestrictedSubtype(parameters) is not null ? AnyColor
        : AnyOne.Match(parameters) is { Success: true } any ? [.. AnyColor.Select(c => new string(c[0], int.Parse(any.Groups["n"].Value)))]
        : Choice.IsMatch(parameters) ? parameters.Split(" or ")
        : Fixed.IsMatch(parameters) ? [parameters]
        : [];

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text) =>
        printed.Face is null ? ReadLine(text, card) : null;

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        var body = LineText.WithoutBattlefront(text, out var battlefront);
        if (body.StartsWith(CountedHead, StringComparison.Ordinal) && body.EndsWith('.'))
        {
            var words = body[CountedHead.Length..^1];
            return ReadCountAmount(words) is not null
                ? new LineReading(Name, words + (battlefront ? BattlefrontSuffix : "")) : null;
        }
        if (battlefront) return null;
        if (text.StartsWith(VariableHead, StringComparison.Ordinal) && text.EndsWith('.'))
        {
            var words = text[VariableHead.Length..^1];
            return words == CountQuantityFamily.GreatestControlledCommanderWords ? new LineReading(Name, words) : null;
        }
        if (text.StartsWith(RestrictedHead, StringComparison.Ordinal))
        {
            return text.EndsWith('.') && PrintedSpendRestriction.ReadFixedCreatureSpell(text[RestrictedHead.Length..^1]) is { } subtype
                ? new LineReading(Name, RestrictedParameters + subtype) : null;
        }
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
        if (p == CountQuantityFamily.GreatestControlledCommanderWords) return VariableHead + p + ".";
        if (ReadCount(p) is { } count)
            return (p.EndsWith(BattlefrontSuffix, StringComparison.Ordinal) ? LineText.BattlefrontPrefix : "")
                + CountedHead + CountQuantityFamily.CountedWords(count) + ".";
        if (p == "any color") return "{T}: Add one mana of any color.";
        if (RestrictedSubtype(p) is { } subtype)
            return $"{RestrictedHead}{LineText.Article(subtype.ToString())} {subtype} creature spell.";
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
            ReadCount(reading.Parameters) is { } count ? CountedFrame(count)
                : new TapManaDef(new Seq<string>(OptionsOf(reading.Parameters).Select(LineText.Symbols)),
                    SpendOnly: RestrictedSubtype(reading.Parameters) is { } subtype
                        ? new SpendOnlyDef(CostSpellFilter.CreatureOfSubtype(subtype)) : null));

    private static QuantityDef? ReadCount(string parameters)
    {
        if (parameters == CountQuantityFamily.GreatestControlledCommanderWords)
            return CountQuantityFamily.ControlledCommanderMaximum;
        if (!parameters.StartsWith("the number of ", StringComparison.Ordinal)) return null;
        var words = parameters.EndsWith(BattlefrontSuffix, StringComparison.Ordinal)
            ? parameters[..^BattlefrontSuffix.Length] : parameters;
        return ReadCountAmount(words);
    }

    private static QuantityDef.OpponentsAttackedThisTurn? ReadCountAmount(string words) =>
        Grammar.Engine.Start().Read<QuantityDef>(NodeKind.Quantity, new Phrase(words))
            as QuantityDef.OpponentsAttackedThisTurn;

    private static TapManaDef CountedFrame(QuantityDef amount) => new(default, Counted: new(amount));

    private static CardSubtype? RestrictedSubtype(string parameters)
    {
        if (!parameters.StartsWith(RestrictedParameters, StringComparison.Ordinal)) return null;
        var name = parameters.AsSpan(RestrictedParameters.Length);
        return Enum.TryParse<CardSubtype>(name, out var subtype) && name.SequenceEqual(subtype.ToString())
            && CreatureTypes.IsCreatureType(subtype) ? subtype : null;
    }

    /// <summary>The record <see cref="Define"/> makes of its own outputs, and nothing else: a record with any other list
    /// of outputs, or with more to it than the outputs, is another shape.</summary>
    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not TapManaDef { Price: null, DamageToController: 0, HoldsSource: false } tap) return null;
        if (tap.Counted is { Amount: var count })
        {
            if (tap != CountedFrame(count) || CountQuantityFamily.CountedWords(count) is not { } words || ReadCount(words) != count)
                return null;
            var writer = new DefinitionSourceWriter(cardName);
            return count.SourceIn(writer) is { } source
                ? AbilitySourceCall.Needing($"WithAbility(new TapManaDef(default, Counted: new({source})))", [.. writer.Namespaces])
                : null;
        }
        var options = tap.Outputs.Select(LineText.Letters).ToList();
        var creatureSubtype = tap.SpendOnly?.Spells.CreatureSubtype;
        var parameters = options.SequenceEqual(AnyColor) ? creatureSubtype is { } subtype
                ? RestrictedParameters + subtype : "any color"
            : AmountOfAnyOneColor(options) is { } amount ? $"{amount} of any one color"
            : string.Join(" or ", options);
        if (Define(new LineReading(Name, parameters)) is not { } defined || !tap.Equals(defined[0])) return null;
        var outputs = string.Join(", ", tap.Outputs.Select(DefinitionLiterals.Literal));
        return creatureSubtype is { } creature
            ? AbilitySourceCall.Needing($"WithAbility(new TapManaDef(Seq.Of({outputs}), SpendOnly: new SpendOnlyDef("
                + $"new CostSpellFilter.Both(new CostSpellFilter.Subtype(CardSubtype.{creature}), new CostSpellFilter.Type(CardType.Creature)))))",
                "Majik.Core.Cards.Types")
            : new AbilitySourceCall($"WithAbility(new TapManaDef(Seq.Of({outputs})))");
    }

    /// <summary>The amount of "N mana of any one color" when <paramref name="options"/> are the five colours each made N
    /// times over, in that order; null for any other list.</summary>
    private static int? AmountOfAnyOneColor(IReadOnlyList<string> options)
    {
        var amount = options.Count == AnyColor.Count ? options[0].Length : 0;
        return amount is >= 2 and <= 9 && options.SequenceEqual(AnyColor.Select(c => new string(c[0], amount))) ? amount : null;
    }
}

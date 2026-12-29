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
    private const string EachHead = "{T}: Add ";
    private const string BattlefrontSuffix = ";" + LineText.Battlefront;

    /// <summary>One mana of any color restricted to casting a creature spell of a named creature type.</summary>
    public const string CreatureSpellMana = "any color for a named creature type";

    /// <summary>Mana with a "Spend this mana only to …" sentence (CR 106.6).</summary>
    public const string LimitedMana = "limited mana";

    /// <summary>One mana of a type for each permanent counted (CR 608.2h).</summary>
    public const string ManaForEach = "one mana for each permanent";

    private const string RestrictedParameters = "any color;";
    private const string RestrictedHead = "{T}: Add one mana of any color. Spend this mana only to cast ";

    public TapForManaFamily() : base("tap-for-mana", "CR 605.1a", "CR 106.4") => Info = Info with
    {
        Item = "Majik-Gaming/majik#6516",
        Form = ProofForm.Scenarios,
        Partitions = [FixedMana, ChoiceOfColours, AnyColorMana, AnyOneColorMana, CountedColorMana, CreatureSpellMana,
            LimitedMana, ManaForEach],
        Exclusions = [.. new[] { FixedMana, ChoiceOfColours, AnyColorMana, AnyOneColorMana, CountedColorMana }
            .Select(partition => new ScenarioExclusion(Scenario.LastKnownInformation,
                "CR 605.3b: unrestricted mana is made immediately and does not read its source when spent", partition))],
    };

    private static readonly Regex Shape = new(
        @"^\{T\}: Add (?:" + FixedManaOutputRow.Shape + @")\.\z",
        RegexOptions.CultureInvariant);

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
        : Limited(reading.Parameters) is not null ? LimitedMana
        : CountedManaOutput.Read(reading.Parameters) is not null ? ManaForEach
        : FixedManaOutputRow.IsAnyOneColor(reading.Parameters) ? AnyOneColorMana
        : FixedManaOutputRow.IsChoice(reading.Parameters) ? ChoiceOfColours
        : FixedManaOutputRow.IsBundle(reading.Parameters) ? FixedMana
        : "";

    /// <summary>The mana of each choice the parameters print, as a mana string: "G"; "B", "G", "U"; "CC"; the five
    /// colours for "any color"; the five colours, each as many times over, for "3 of any one color". Empty for
    /// parameters the family does not read.</summary>
    public static IReadOnlyList<string> OptionsOf(string parameters) =>
        RestrictedSubtype(parameters) is not null ? AnyColor
        : FixedManaOutputRow.Options(Limited(parameters)?.Output ?? parameters);

    private static (string Output, SpendOnlyDef Only, bool Uncounterable)? Limited(string parameters)
    {
        var cut = parameters.IndexOf(";cast ", StringComparison.Ordinal);
        return cut > 0 && SpendLimitPhrase.Read(parameters[(cut + 1)..].Replace("%2C", ",", StringComparison.Ordinal)) is { } limit
            ? (parameters[..cut], limit.Only, limit.Uncounterable) : null;
    }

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
        if (text.StartsWith(RestrictedHead, StringComparison.Ordinal) && text.EndsWith('.')
            && PrintedSpendRestriction.ReadFixedCreatureSpell(text[RestrictedHead.Length..^1]) is { } subtype)
            return new LineReading(Name, RestrictedParameters + subtype);
        if (SpendLimitPhrase.Split(text, out var line, out var limit))
            return SpendLimitPhrase.Read(limit) is not null && FixedManaOutputRow.From(Shape.Match(line)) is { } limited
                ? new LineReading(Name, limited + ";" + limit.Replace(",", "%2C", StringComparison.Ordinal)) : null;
        if (text.StartsWith(EachHead, StringComparison.Ordinal) && text.EndsWith('.')
            && CountedManaOutput.Read(text[EachHead.Length..^1]) is { } each)
            return new LineReading(Name, each.Print());
        return FixedManaOutputRow.From(Shape.Match(text)) is { } output ? new LineReading(Name, output) : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        var p = reading.Parameters;
        if (p == CountQuantityFamily.GreatestControlledCommanderWords) return VariableHead + p + ".";
        if (ReadCount(p) is { } count)
            return (p.EndsWith(BattlefrontSuffix, StringComparison.Ordinal) ? LineText.BattlefrontPrefix : "")
                + CountedHead + CountQuantityFamily.CountedWords(count) + ".";
        if (RestrictedSubtype(p) is { } subtype)
            return $"{RestrictedHead}{LineText.Article(subtype.ToString())} {subtype} creature spell.";
        if (Limited(p) is { } limited)
            return FixedManaOutputRow.Print(limited.Output) is { } mana
                && SpendLimitPhrase.WordsOf(limited.Only, limited.Uncounterable) is { } words
                ? $"{{T}}: Add {mana}.{SpendLimitPhrase.Sentence(words)}" : null;
        if (CountedManaOutput.Read(p) is { } each) return EachHead + each.Print() + ".";
        return FixedManaOutputRow.Print(p) is { } output ? $"{{T}}: Add {output}." : null;
    }

    /// <summary>One <see cref="TapManaDef"/> for the line: its outputs are the choices in printed order, each the mana one
    /// activation makes.</summary>
    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Self is not null || reading.Rest is not null || TryRender(reading) is null ? null : Seq.Of<AbilityDef>(
            ReadCount(reading.Parameters) is { } count ? CountedFrame(count)
                : CountedManaOutput.Read(reading.Parameters) is { } each ? new TapManaDef(default, Counted: each.Define())
                : Limited(reading.Parameters) is { } limited ? new TapManaDef(
                    new Seq<string>(OptionsOf(reading.Parameters).Select(LineText.Symbols)), SpendOnly: limited.Only,
                    Rider: limited.Uncounterable ? new ManaRiderDef.SpellCantBeCountered() : null)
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
        if (ability is not TapManaDef { Price: null, MaterialCost: null, DamageToController: 0, HoldsSource: false } tap) return null;
        if (tap.Counted is { } perPermanent && CountedManaOutput.Of(perPermanent) is { } each)
            return tap == new TapManaDef(default, Counted: perPermanent)
                ? each.Write(cardName, argument => $"WithAbility(new TapManaDef(default, {argument}))") : null;
        if (tap.SpendOnly is { } only && !(only is { AbilitiesOf: null, AnyAbility: false, Words: null }
                && tap.Rider is null && tap.Outputs.Select(LineText.Letters).SequenceEqual(AnyColor)))
        {
            var limit = SpendLimitPhrase.WordsOf(only, tap.Rider is not null);
            var parameters2 = FixedManaOutputRow.ParametersOf(tap.Outputs.Select(LineText.Letters).ToList()) + ";" + limit;
            if (limit is null || SpendLimitPhrase.Arguments(tap) is not { } arguments
                || Define(new LineReading(Name, parameters2.Replace(",", "%2C", StringComparison.Ordinal))) is not { } again
                || !tap.Equals(again[0])) return null;
            return AbilitySourceCall.Needing(
                $"WithAbility(new TapManaDef(Seq.Of({string.Join(", ", tap.Outputs.Select(DefinitionLiterals.Literal))}){arguments}))",
                "Majik.Core.Cards.Types");
        }

        if (tap.Rider is not null) return null;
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
        var parameters = creatureSubtype is { } subtype && options.SequenceEqual(AnyColor)
            ? RestrictedParameters + subtype : FixedManaOutputRow.ParametersOf(options);
        if (Define(new LineReading(Name, parameters)) is not { } defined || !tap.Equals(defined[0])) return null;
        var outputs = string.Join(", ", tap.Outputs.Select(DefinitionLiterals.Literal));
        return creatureSubtype is { } creature
            ? AbilitySourceCall.Needing($"WithAbility(new TapManaDef(Seq.Of({outputs}), SpendOnly: new SpendOnlyDef("
                + $"new CostSpellFilter.Both(new CostSpellFilter.Subtype(CardSubtype.{creature}), new CostSpellFilter.Type(CardType.Creature)))))",
                "Majik.Core.Cards.Types")
            : new AbilitySourceCall($"WithAbility(new TapManaDef(Seq.Of({outputs})))");
    }

}

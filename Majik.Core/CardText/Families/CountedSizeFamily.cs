using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A creature's own characteristic-defining paragraph whose stars are a counted number (CR 208.2a, 604.3, 613.4a), on a
/// one-faced creature: "~'s power and toughness are each equal to [value].", "~'s power is equal to [value].", "~'s toughness
/// is equal to [value]." and "~'s power is equal to [value] and its toughness is equal to that number plus 1.".
/// <para>The value is "your life total", "the number of [noun]", "twice the number of [noun]", "[N] plus the number of
/// [noun]", "the number of [noun] plus the number of [noun]", or the greatest or total mana value of a group.
/// <see cref="CountNoun"/> reads the group. The ability word, when present, is retained in the citation, as is the printed
/// offset beside a star ("N+*").</para>
/// <para>Left unread: "Forests you control" for both stars, which is <see cref="ForestCountCharacteristicFamily"/>'s; a
/// noun <see cref="CountNoun"/> does not read; devotion; counters on the source; this turn's events; a chosen
/// player or an exiled card; a transforming, modal or adventure face; a Vehicle; and any word after the value.</para>
/// <para>Parameters: <c>each</c>, <c>power</c>, <c>toughness</c> or <c>next</c>, the printed ability word when present,
/// then the value's words: <c>each the number of lands you control</c>.</para>
/// </summary>
public sealed partial class CountedSizeFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "counted-size";
    internal const string Project = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348809157";
    private const string Both = "each ";
    private const string PowerOnly = "power ";
    private const string ToughnessOnly = "toughness ";
    private const string NextOne = "next ";
    private const string Domain = "Domain ";
    private const string DomainLabel = "Domain — ";
    private const string StrangeNewWorlds = "Strange new worlds ";
    private const string StrangeNewWorldsLabel = "Strange new worlds — ";
    private const string BothEnding = "'s power and toughness are each equal to ";
    private const string PowerEnding = "'s power is equal to ";
    private const string ToughnessEnding = "'s toughness is equal to ";
    private const string AndNext = " and its toughness is equal to that number plus 1";
    private const string TopOfTheFoodChain = "Top of the Food Chain ";
    private const string TopOfTheFoodChainLabel = "Top of the Food Chain — ";
    private const string Vivid = "Vivid ";
    private const string VividLabel = "Vivid — ";
    private const string Number = "the number of ";
    private const string Twice = "twice the number of ";
    private const string PlusNumber = " plus the number of ";

    private enum Stats { Each, Power, Toughness, Next }

    [GeneratedRegex(@"^(?<k>[1-9]) plus the number of (?<noun>.+)$")]
    private static partial Regex PlusValue();

    public CountedSizeFamily() : base(FamilyName, "CR 208.2a", "CR 604.3", "CR 613.4a", "CR 109.5") =>
        Info = Info with { Item = Project };

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (card is not { Layout: null or "normal", Faces.Count: 0, Power: not null, Toughness: not null }
            || printed.Face is not null || !LineText.HasOneFace(card) || !LineText.IsA(card, "Creature")) return null;
        if (!text.Contains(" equal to ", StringComparison.Ordinal)) return null;
        var line = Normalised(text, card);
        var word = AbilityWord(line, printed: true);
        var label = Label(word);
        var size = line[label.Length..];
        if (!size.EndsWith('.')) return null;
        var (stats, value) = Split(size[..^1]);
        if (value is null) return null;
        var reading = new LineReading(Name, Prefix(stats) + word + value, OwnName)
        {
            NamedSource = NamedQualityWords.SourceFor(value, card),
        };
        // The stars the line supplies are the ones the card prints.
        if (Parse(reading) is not var (_, _, quantity) || !PrintsTheStars(stats, quantity, card)) return null;
        return PrintLine(reading) == line ? reading : null;
    }

    private static (Stats Stats, string? Value) Split(string line)
    {
        if (After(line, BothEnding) is { } each) return (Stats.Each, each);
        if (After(line, PowerEnding) is { } power)
            return power.EndsWith(AndNext, StringComparison.Ordinal)
                ? (Stats.Next, power[..^AndNext.Length]) : (Stats.Power, power);
        return (Stats.Toughness, After(line, ToughnessEnding));

        static string? After(string line, string ending) =>
            line.StartsWith(OwnName + ending, StringComparison.Ordinal) ? line[(OwnName + ending).Length..] : null;
    }

    // CR 208.2a: a value that adds a printed number is printed with that number beside the star.
    private static bool PrintsTheStars(Stats stats, Quantity value, CardEntity card)
    {
        var star = value is Quantity.Sum { A: Quantity.Constant { Value: var added } } ? $"{added}+*" : "*";
        return stats switch
        {
            Stats.Each => card.Power == star && card.Toughness == star,
            Stats.Power => card.Power == star && int.TryParse(card.Toughness, out _),
            Stats.Toughness => int.TryParse(card.Power, out _) && card.Toughness == star,
            _ => star == "*" && card.Power == "*" && card.Toughness is "1+*" or "*+1",
        };
    }

    private static string Prefix(Stats stats) => stats switch
    {
        Stats.Each => Both, Stats.Power => PowerOnly, Stats.Toughness => ToughnessOnly, _ => NextOne,
    };

    private static string AbilityWord(string text, bool printed)
    {
        if (text.StartsWith(printed ? DomainLabel : Domain, StringComparison.Ordinal)) return Domain;
        if (text.StartsWith(printed ? StrangeNewWorldsLabel : StrangeNewWorlds, StringComparison.Ordinal)) return StrangeNewWorlds;
        if (text.StartsWith(printed ? TopOfTheFoodChainLabel : TopOfTheFoodChain, StringComparison.Ordinal)) return TopOfTheFoodChain;
        if (text.StartsWith(printed ? VividLabel : Vivid, StringComparison.Ordinal)) return Vivid;
        return "";
    }

    private static string Label(string word) => word switch
    {
        Domain => DomainLabel,
        StrangeNewWorlds => StrangeNewWorldsLabel,
        TopOfTheFoodChain => TopOfTheFoodChainLabel,
        Vivid => VividLabel,
        _ => "",
    };

    private static (Stats Stats, string Word, Quantity Value)? Parse(LineReading reading)
    {
        var parameters = reading.Parameters;
        Stats? stats = null;
        foreach (var each in Enum.GetValues<Stats>())
            if (parameters.StartsWith(Prefix(each), StringComparison.Ordinal)) stats = each;
        if (stats is not { } kind) return null;
        var afterStats = parameters[Prefix(kind).Length..];
        var word = AbilityWord(afterStats, printed: false);
        var words = afterStats[word.Length..];
        // One family for a line: the Forest count of both stars has a family of its own.
        if (kind == Stats.Each && words == Number + "Forests you control") return null;
        var value = Value(words, reading.NamedSource);
        if (word == StrangeNewWorlds && value is not Quantity.DistinctOf { Measure: Quantity.DistinctMeasure.Name }
            || word == Vivid && value is not Quantity.DistinctOf { Measure: Quantity.DistinctMeasure.Color }
            || word == TopOfTheFoodChain && value is not Quantity.GreatestManaValueOf) return null;
        return value is null ? null : (kind, word, value);
    }

    private static Quantity? Value(string words, CardEntity? card)
    {
        if (words.StartsWith(Twice, StringComparison.Ordinal))
            return Counted(words[Twice.Length..]) is { } twice ? twice * 2 : null;
        if (words.Length > 0 && char.IsAsciiDigit(words[0]) && PlusValue().Match(words) is { Success: true } plus)
            return Counted(plus.Groups["noun"].Value) is { } counted
                ? Quantity.Of(int.Parse(plus.Groups["k"].Value, CultureInfo.InvariantCulture)) + counted : null;
        if (!words.StartsWith(Number, StringComparison.Ordinal) || !words.Contains(PlusNumber, StringComparison.Ordinal))
            return CountNoun.LiveValue(words, card);
        var nouns = words[Number.Length..].Split(PlusNumber);
        return nouns.Length == 2 && Counted(nouns[0]) is { } first && Counted(nouns[1]) is { } second ? first + second : null;

        Quantity? Counted(string noun) => CountNoun.Read(noun, plural: true,
            andOr: noun.Contains(" and/or ", StringComparison.Ordinal), card: card);
    }

    protected override string SelfOf(CardEntity? card) => OwnName;

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Rest is not null || Parse(reading) is not var (stats, word, _)) return null;
        var value = reading.Parameters[(Prefix(stats).Length + word.Length)..];
        var ending = stats switch { Stats.Each => BothEnding, Stats.Toughness => ToughnessEnding, _ => PowerEnding };
        return Label(word) + OwnName + ending + value + (stats == Stats.Next ? AndNext : "") + ".";
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Parse(reading) is var (stats, _, value)
            ? Seq.Of<AbilityDef>(stats switch
            {
                Stats.Each => new CountedPowerToughnessDef(value, value),
                Stats.Power => new CountedPowerToughnessDef(value, null),
                Stats.Toughness => new CountedPowerToughnessDef(null, value),
                _ => new CountedPowerToughnessDef(value, OneMore(value)),
            }) : null;

    private static Quantity OneMore(Quantity value) => value + Quantity.Of(1);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not CountedPowerToughnessDef { Power: var power, Toughness: var toughness }
            || power is not null && toughness is not null && toughness != power && toughness != OneMore(power)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var first = power is null ? "null" : QuantitySource.Write(power, writer);
        var second = toughness is null ? "null" : QuantitySource.Write(toughness, writer);
        if (first is null || second is null) return null;
        return AbilitySourceCall.Needing(
            $"WithAbility(new CountedPowerToughnessDef({first},\n            {second}))",
            [.. writer.Namespaces, "Majik.Core.Layers"]);
    }
}

using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using System.Globalization;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You control a Vampire", "you control another creature with power 4 or greater", "you control an Ashiok
/// planeswalker": the player controls a permanent the noun names (CR 109.5). "Another" leaves the judged
/// permanent out.
/// </summary>
public sealed partial class YouControlFamily : INodeFamily<ConditionDef.YouControl>
{
    [GeneratedRegex(@"^You control (?<noun>(?:an?|another) .+?)(?: with (?<measure>power|toughness) (?<value>0|[1-9][0-9]*) or (?<direction>greater|less))?$")]
    private static partial Regex Printed();

    public string Id => "condition.you-control";

    public NodeKind Kind => NodeKind.Condition;

    public Type NodeType => typeof(ConditionDef.YouControl);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 109.5", "CR 604.1"],
        Item = ConditionPhrases.Item,
        Form = ProofForm.PerCardGames,
    };

    public ConditionDef.YouControl? Read(Phrase phrase, IGrammar grammar)
    {
        if (Printed().Match(phrase.Text) is not { Success: true } m) return null;
        var noun = m.Groups["noun"].Value;
        if (!m.Groups["value"].Success && ReadAlternatives(noun) is { } either)
            return new ConditionDef.YouControl(either, ArticleEach: true);
        // "an Ashiok planeswalker" names a type; "a planeswalker" is the plain noun.
        var filter = noun.EndsWith(Planeswalker, StringComparison.Ordinal) && noun.Split(' ').Length == 3
            ? NamedPlaneswalker(noun)
            : PermanentWords(noun, phrase.Card) ?? grammar.Read<ObjectFilter>(NodeKind.Filter, phrase with { Text = noun });
        if (filter is null) return null;
        if (!m.Groups["value"].Success) return new ConditionDef.YouControl(filter);
        if (!int.TryParse(m.Groups["value"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) return null;
        var atLeast = m.Groups["direction"].Value == "greater";
        return new ConditionDef.YouControl(filter & (m.Groups["measure"].Value == "toughness"
            ? new ObjectFilter.ToughnessCompared(value, atLeast) : new ObjectFilter.PowerCompared(value, atLeast)));
    }

    public string Render(ConditionDef.YouControl node, IRenderer renderer)
    {
        if (node.ArticleEach)
        {
            if (node.Filter is not ObjectFilter.Or(var first, var second)
                || PermanentNounFamily.Print(first) is not { } left || PermanentNounFamily.Print(second) is not { } right)
                throw new InvalidOperationException("Each alternative needs its own noun and article.");
            return $"You control {left} or {right}";
        }

        if (PermanentWordsOf(node.Filter) is { } words) return $"You control {words}";
        var filter = node.Filter;
        var power = "";
        if (filter is ObjectFilter.And { B: ObjectFilter.PowerCompared compared } qualified)
        {
            filter = qualified.A;
            power = $" with power {compared.Value.ToString(CultureInfo.InvariantCulture)} or {(compared.AtLeast ? "greater" : "less")}";
        }
        else if (filter is ObjectFilter.And { B: ObjectFilter.ToughnessCompared toughness } tough)
        {
            filter = tough.A;
            power = $" with toughness {toughness.Value.ToString(CultureInfo.InvariantCulture)} or {(toughness.AtLeast ? "greater" : "less")}";
        }

        var other = filter is ObjectFilter.And { B: ObjectFilter.NotTheSource };
        var rest = other ? ((ObjectFilter.And)filter).A : filter;
        var noun = rest is ObjectFilter.And { A: ObjectFilter.HasCardType { Type: CardType.Planeswalker }, B: ObjectFilter.HasCardSubtype named }
            ? $"{(other ? "another" : SliceInfo.Article(named.Subtype.ToString()))} {named.Subtype}{Planeswalker}"
            : renderer.Render(NodeKind.Filter, filter);
        return $"You control {noun}{power}";
    }

    private const string Planeswalker = " planeswalker";
    private const string Enchanted = "an enchantment or an enchanted permanent";
    private const string SnowLand = "a snow land";
    private const string BasicLand = "a basic land";
    private static readonly ObjectFilter Basic = ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic);

    // "a blue permanent", "a 1/1 creature", "another 1/1 creature".
    [GeneratedRegex(@"^a (?<color>white|blue|black|red|green) permanent$")]
    private static partial Regex Colored();

    [GeneratedRegex(@"^(?<article>a|another) (?<power>[0-9]|1[0-9])/(?<toughness>[0-9]|1[0-9]) creature$")]
    private static partial Regex Sized();

    [GeneratedRegex(@"^a permanent with an? (?<kind>\S+) counter on it$")]
    private static partial Regex Marked();

    // CR 205.3. "Another" qualifies only the alternative it precedes.
    internal static ObjectFilter? ReadAlternatives(string noun)
    {
        var split = noun.IndexOf(" or ", StringComparison.Ordinal);
        if (split < 0 || !noun.AsSpan(split + 4).Contains(' ')) return null;
        return PermanentNounFamily.ReadWords(noun[..split]) is { } first
            && PermanentNounFamily.ReadWords(noun[(split + 4)..]) is { } second
            && second is ObjectFilter.HasCardSubtype
            && first is ObjectFilter.HasCardSubtype or ObjectFilter.And(ObjectFilter.HasCardSubtype, ObjectFilter.NotTheSource)
            ? first | second : null;
    }

    // The noun phrases about a permanent that the shared noun family does not read.
    private static ObjectFilter? PermanentWords(string noun, CardEntity? card)
    {
        if (noun == Enchanted)
            return ObjectFilter.Is(CardType.Enchantment) | ObjectFilter.HasAttached(ObjectFilter.Is(CardSubtype.Aura));
        if (noun == SnowLand) return ObjectFilter.Is(CardSupertype.Snow) & ObjectFilter.Is(CardType.Land);
        if (noun == BasicLand) return Basic;
        if (ControlledPermanentWords.Read(noun) is { } control) return control;
        if (Marked().Match(noun) is { Success: true } marked
            && CounterWords.Of(marked.Groups["kind"].Value) is { Kind: CounterWordKind.Marker } kind)
            return ObjectFilter.HasCounters(kind.Counter);
        if (Colored().Match(noun) is { Success: true } colored)
            return ObjectFilter.Is(Enum.Parse<ManaColor>(colored.Groups["color"].Value, ignoreCase: true));
        if (Sized().Match(noun) is not { Success: true } sized)
            return ComplexNoun(noun, card);
        var filter = ObjectFilter.Is(CardType.Creature) & new ObjectFilter.ExactPt(
            int.Parse(sized.Groups["power"].Value, CultureInfo.InvariantCulture),
            int.Parse(sized.Groups["toughness"].Value, CultureInfo.InvariantCulture));
        return sized.Groups["article"].Value == "another" ? filter & ObjectFilter.Other : filter;
    }

    private static string? PermanentWordsOf(ObjectFilter filter)
    {
        var other = filter is ObjectFilter.And { B: ObjectFilter.NotTheSource };
        var rest = other ? ((ObjectFilter.And)filter).A : filter;
        if (filter == Basic) return BasicLand;
        if (rest is ObjectFilter.And { A: ObjectFilter.HasCardType { Type: CardType.Creature }, B: ObjectFilter.ExactPt size })
            return $"{(other ? "another" : "a")} {size.Power.ToString(CultureInfo.InvariantCulture)}/{size.Toughness.ToString(CultureInfo.InvariantCulture)} creature";
        return filter switch
        {
            ObjectFilter.WithCounters { Kind: { } counter, AtLeast: 1 }
                when CounterWords.Of(counter) is { Kind: CounterWordKind.Marker } kind =>
                $"a permanent with {SliceInfo.Article(kind.Word)} {kind.Word} counter on it",
            ObjectFilter.Or
            {
                A: ObjectFilter.HasCardType { Type: CardType.Enchantment },
                B: ObjectFilter.WithAttached { Attachment: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Aura } },
            } => Enchanted,
            ObjectFilter.And
            {
                A: ObjectFilter.HasCardSupertype { Supertype: CardSupertype.Snow },
                B: ObjectFilter.HasCardType { Type: CardType.Land },
            } => SnowLand,
            ObjectFilter.And
            {
                A: ObjectFilter.HasCardType { Type: CardType.Land },
                B: ObjectFilter.And(ObjectFilter.HasCardSubtype first, ObjectFilter.HasCardSubtype second),
            } when LandSubtypes.All.Contains(first.Subtype) && LandSubtypes.All.Contains(second.Subtype) =>
                LandSubtypeNoun(SubtypeNames.Printed(first.Subtype), SubtypeNames.Printed(second.Subtype)),
            ObjectFilter.HasColor color => $"a {color.Color.ToString().ToLowerInvariant()} permanent",
            _ => ControlledPermanentWords.Print(filter) ?? ComplexWords(filter),
        };
    }

    // Read compound type, keyword and counter qualifiers with the same noun that describes a sweep.
    private static ObjectFilter? ComplexNoun(string noun, CardEntity? card)
    {
        var space = noun.IndexOf(' ', StringComparison.Ordinal);
        if (space < 0) return null;
        var article = noun[..space];
        var words = noun[(space + 1)..];
        var split = words.IndexOf(' ');
        if (split < 0) return null;
        if (SubtypeNames.TryParse(words[..split], out var first) && LandSubtypes.All.Contains(first)
            && SubtypeNames.TryParse(words[(split + 1)..], out var second) && LandSubtypes.All.Contains(second)
            && first != second && noun == LandSubtypeNoun(SubtypeNames.Printed(first), SubtypeNames.Printed(second)))
            return ObjectFilter.Is(CardType.Land) & (ObjectFilter.Is(first) & ObjectFilter.Is(second));
        var each = article == "another" ? "each other " : "each ";
        return AffectedGroupFamily.ReadSweepGroup(each + words, card) is { Filter: ZoneSelector group, ManaValue: null }
            && ComplexWords(group.Filter) == noun ? group.Filter : null;
    }

    private static string LandSubtypeNoun(string first, string second) => $"{SliceInfo.Article(first)} {first} {second}";

    private static string? ComplexWords(ObjectFilter filter)
    {
        if (filter is not ObjectFilter.And
            || filter is ObjectFilter.And { B: ObjectFilter.NotTheSource, A: not ObjectFilter.And }
            || filter is ObjectFilter.And { B: ObjectFilter.IsTappedNow or ObjectFilter.PowerCompared }
            || AffectedGroupFamily.PrintSweepGroup(new Affected.Each(Selector.Permanents(filter), distributive: true))
                is not { } each || !each.StartsWith("each ", StringComparison.Ordinal)) return null;
        var words = each[5..];
        return words.StartsWith("other ", StringComparison.Ordinal) ? "another " + words[6..]
            : $"{SliceInfo.Article(words)} {words}";
    }

    // "an Ashiok planeswalker": a planeswalker with that planeswalker type (CR 205.3j). "A creature or planeswalker"
    // is the noun family's list and reads as no subtype here.
    private static ObjectFilter? NamedPlaneswalker(string noun)
    {
        var words = noun.Split(' ');
        if (words.Length != 3 || !Enum.TryParse<CardSubtype>(words[1], ignoreCase: false, out var type) || type.ToString() != words[1])
            return null;
        if (words[0] != "another" && words[0] != SliceInfo.Article(words[1])) return null;
        var named = ObjectFilter.Is(CardType.Planeswalker) & ObjectFilter.Is(type);
        return words[0] == "another" ? named & ObjectFilter.Other : named;
    }
}

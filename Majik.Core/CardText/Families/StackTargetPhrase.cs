using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>
/// One spell or ability on the stack (CR 115.1a, 601.2c, 608.2b). The reader writes a selector from the printed words
/// when the card is generated. The spell-only phrases can include a filter. The ability phrases name kinds of entry.
/// </summary>
internal static partial class StackTargetPhrase
{
    private const string Type = "(?:artifact|creature|enchantment|instant|sorcery|planeswalker)";
    private const string Color = "(?:white|blue|black|red|green)";
    private static readonly (StackObjectKind Kind, string Words)[] AbilityTargets =
    [
        (StackObjectKind.Activated, "target activated ability"),
        (StackObjectKind.Ability, "target activated or triggered ability"),
        (StackObjectKind.Any, "target spell, activated ability, or triggered ability"),
    ];

    // Card types (CR 205.2a), a type or colour left out, the colours (CR 105.2), "legendary" (CR 205.4a), a mana value
    // (CR 202.3) and "you don't control" (CR 109.5).
    [GeneratedRegex("^target "
        + "(?:(?<quality>" + Color + "(?: or " + Color + ")?|multicolored|colorless|legendary|" + HistoricNoun.Word + "|non(?:white|blue|black|red|green|artifact|enchantment)) )?"
        + "(?:(?<type>noncreature|" + Type + "(?: or " + Type + ")?|" + Type + ", " + Type + ", or " + Type + ") )?"
        + @"spell(?: with mana value (?<value>\d+|X)(?: or (?<bound>less|greater))?)?(?<control> you(?: don't)? control)?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    /// <summary>The requirement of <paramref name="phrase"/>, or null when it is not one of these.</summary>
    internal static TargetSpec? Read(string phrase)
    {
        foreach (var (kind, words) in AbilityTargets)
            if (phrase == words) return new TargetSpec(new StackObjectSelector(kind), 1, 1, TargetRules.None) { Description = words };
        return ReadSpell(phrase);
    }

    /// <summary>A requirement that only names spells.</summary>
    internal static TargetSpec? ReadSpell(string phrase)
    {
        var words = Printed().Match(phrase);
        if (!words.Success) return null;
        ObjectFilter? filter = null;
        if (words.Groups["quality"] is { Success: true, Value: var quality }) And(AnyOf(quality));
        if (words.Groups["type"] is { Success: true, Value: var type }) And(AnyOf(type));
        if (words.Groups["value"] is { Success: true, Value: var value })
        {
            int? number = null;
            if (value != "X")
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var printed)) return null;
                number = printed;
            }

            And(new ObjectFilter.SpellManaValue(number,
                words.Groups["bound"].Value switch { "greater" => true, "less" => false, _ => null }));
        }

        if (words.Groups["control"] is { Success: true, Value: var control })
            And(control == " you control" ? ObjectFilter.YouControl : ObjectFilter.OpponentControls);
        var spec = Describe(new TargetSpec(Selector.Spells(filter ?? ObjectFilter.Any), 1, 1, new TargetRules()));
        return spec.Description == phrase ? spec : null;

        void And(ObjectFilter term) => filter = filter is null ? term : filter & term;
    }

    /// <summary>The requirement with the prompt's words, which are written from its filter.</summary>
    internal static TargetSpec Describe(TargetSpec spec) => spec with
    {
        Description = Print(spec) ?? throw new InvalidOperationException("The filter has no printed wording for a stack target."),
    };

    /// <summary>The words of a requirement for one spell or ability, if this reader recognizes it.</summary>
    internal static string? Print(TargetSpec spec)
    {
        if (spec is not { Min: 1, Max: 1, MaximumQuantity: null } || spec.Rules != TargetRules.None) return null;
        if (spec.Filter is StackObjectSelector abilities)
        {
            foreach (var (kind, words) in AbilityTargets)
                if (kind == abilities.Kinds) return words;
            return null;
        }
        if (spec.Filter is not SpellSelector { Filter: var filter }) return null;
        List<string> before = [];
        var after = "";
        foreach (var term in Terms(filter))
        {
            if (term is ObjectFilter.SpellManaValue value)
                after += $" with mana value {value.Value?.ToString(CultureInfo.InvariantCulture) ?? "X"}"
                    + value.AtLeast switch { true => " or greater", false => " or less", null => "" };
            else if (term == ObjectFilter.OpponentControls) after += " you don't control";
            else if (term == ObjectFilter.YouControl) after += " you control";
            else if (WordsOf(term) is { } words) before.Add(words);
            else return null;
        }

        return $"target {string.Concat(before.Select(word => word + " "))}spell{after}";
    }

    private static IEnumerable<ObjectFilter> Terms(ObjectFilter filter) => filter switch
    {
        ObjectFilter.AnyObject => [],
        ObjectFilter.And(var a, var b) => Terms(a).Concat(Terms(b)),
        _ => [filter],
    };

    private static ObjectFilter AnyOf(string words) =>
        Regex.Split(words, ", or |, | or ").Select(Term).Aggregate((a, b) => a | b);

    private static ObjectFilter Term(string word) => word switch
    {
        "multicolored" => ObjectFilter.Multicolored,
        "colorless" => TargetPhraseFamily.Colorless,
        "legendary" => ObjectFilter.Is(CardSupertype.Legendary),
        HistoricNoun.Word => ObjectFilter.Historic,
        _ when word.StartsWith("non", StringComparison.Ordinal) => !Term(word[3..]),
        _ when Enum.TryParse<ManaColor>(word, ignoreCase: true, out var color) => ObjectFilter.Is(color),
        _ => ObjectFilter.Is(Enum.Parse<CardType>(word, ignoreCase: true)),
    };

    private static string? WordsOf(ObjectFilter term)
    {
        if (term == TargetPhraseFamily.Colorless) return "colorless";
        List<string> words = [];
        foreach (var part in Alternatives(term))
        {
            if (WordOf(part) is not { } word) return null;
            words.Add(word);
        }

        return words switch
        {
            [var only] => only,
            [var first, var second] => $"{first} or {second}",
            _ => $"{string.Join(", ", words.SkipLast(1))}, or {words[^1]}",
        };
    }

    private static IEnumerable<ObjectFilter> Alternatives(ObjectFilter filter) =>
        filter is ObjectFilter.Or(var a, var b) ? Alternatives(a).Concat(Alternatives(b)) : [filter];

    private static string? WordOf(ObjectFilter term) => term switch
    {
        ObjectFilter.ColorsCounted { Several: true } => "multicolored",
        ObjectFilter.HasCardSupertype { Supertype: CardSupertype.Legendary } => "legendary",
        ObjectFilter.IsHistoricObject => HistoricNoun.Word,
        ObjectFilter.HasColor { Color: var color } => color.ToString().ToLowerInvariant(),
        ObjectFilter.HasCardType { Type: var type } => type.ToString().ToLowerInvariant(),
        ObjectFilter.Not { A: ObjectFilter.HasColor or ObjectFilter.HasCardType } not => "non" + WordOf(not.A),
        _ => null,
    };
}

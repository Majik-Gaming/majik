using Majik.Core.Cards;
using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;
using Majik.Core.Targeting;

namespace Majik.Core.Costs;

/// <summary>
/// The printed noun of a cost or condition ("Blood tokens", "artifact or
/// creature", "Eldrazi Scions", "legendary creature", "nontoken artifacts",
/// "snow land"), read into what an object must be. Alternatives are joined by
/// "or" or "and/or"; every word of one alternative must hold. "Permanent" names
/// no type (CR 110.1). Read from the layers (CR 613) when it is asked.
/// </summary>
public sealed class PermanentNoun
{
    private sealed record Alternative(
        IReadOnlyList<CardSupertype> Supertypes, IReadOnlyList<CardType> Types,
        IReadOnlyList<CardSubtype> Subtypes, IReadOnlyList<CardSubtype> ExcludedSubtypes,
        bool? Token, IReadOnlyList<ManaColor> Colors, bool? Plural);

    // Printed plurals that are not the word with an "s" (CR 205.3m), and the words that are both.
    private static readonly FrozenDictionary<string, string> IrregularPlurals = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Allies"] = "Ally", ["Elves"] = "Elf", ["Dwarves"] = "Dwarf", ["Wolves"] = "Wolf", ["Werewolves"] = "Werewolf",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> SameInBothNumbers =
        new[] { "Merfolk", "Myr", "Kithkin" }.ToFrozenSet(StringComparer.Ordinal);

    private readonly IReadOnlyList<Alternative> _alternatives;

    private PermanentNoun(string text, IReadOnlyList<Alternative> alternatives)
    {
        Text = text;
        _alternatives = alternatives;
    }

    /// <summary>The noun as printed.</summary>
    public string Text { get; }

    internal ObjectFilter ToFilter() => _alternatives.Select(ToFilter).Aggregate((a, b) => a | b);

    private static ObjectFilter ToFilter(Alternative alternative)
    {
        var filters = alternative.Supertypes.Select(ObjectFilter.Is)
            .Concat(alternative.Types.Select(ObjectFilter.Is))
            .Concat(alternative.Subtypes.Select(ObjectFilter.Is))
            .Concat(alternative.ExcludedSubtypes.Select(s => !ObjectFilter.Is(s)))
            .Concat(alternative.Colors.Select(ObjectFilter.Is));
        var basis = alternative.Token switch { true => ObjectFilter.Token, false => !ObjectFilter.Token, null => ObjectFilter.Any };
        return filters.Aggregate(basis, (a, b) => a & b);
    }

    public bool Matches(ICard card) => _alternatives.Any(a =>
        a.Supertypes.All(type => CurrentCharacteristics.HasSupertype(card, type))
        && a.Types.All(t => CurrentCharacteristics.HasType(card, t))
        && a.Subtypes.All(s => CurrentCharacteristics.HasSubtype(card, s))
        && !a.ExcludedSubtypes.Any(s => CurrentCharacteristics.HasSubtype(card, s))
        && (a.Token is null || (card is Permanent { IsToken: true }) == a.Token)
        && a.Colors.All(CurrentCharacteristics.Colors(card).Contains));

    public bool Matches(Permanent permanent) => Matches((ICard)permanent);

    /// <summary>Whether the noun is the number a count of <paramref name="count"/> takes: singular for one, plural for more.</summary>
    internal bool AgreesWith(int count) => _alternatives.All(a =>
        a.Plural is { } plural ? plural == (count != 1) : a.Subtypes.Count > 0);

    // "white and/or blue creatures": a creature of either color (or both).
    private static readonly Regex EitherColor = new(
        @"^(?<a>white|blue|black|red|green) and/or (?<b>white|blue|black|red|green) (?<noun>.+)$", RegexOptions.Compiled);

    /// <summary>The noun <paramref name="text"/> says, or null when a word of
    /// it is no color, supertype, card type, subtype or "token".</summary>
    public static PermanentNoun? Parse(string text)
    {
        var alternatives = new List<Alternative>();
        var phrases = EitherColor.Match(text) is { Success: true } either
            ? [$"{either.Groups["a"].Value} {either.Groups["noun"].Value}", $"{either.Groups["b"].Value} {either.Groups["noun"].Value}"]
            : text.Contains(", and/or ", StringComparison.Ordinal)
                ? text.Replace(", and/or ", ", ", StringComparison.Ordinal).Split(", ")
                : text.Split(OrWords, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in phrases)
        {
            var colors = new List<ManaColor>();
            var supertypes = new List<CardSupertype>();
            var types = new List<CardType>();
            var subtypes = new List<CardSubtype>();
            var excludedSubtypes = new List<CardSubtype>();
            bool? token = null;
            // The number of the last word, the head of the phrase: "artifact creatures" is plural.
            bool? plural = null;
            foreach (var word in part.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (word is "token" or "tokens") (token, plural) = (true, word.EndsWith('s'));
                else if (word == "nontoken") token = false;
                else if (word.StartsWith("non-", StringComparison.Ordinal) && Read(word[4..], excludedSubtypes)) { }
                else if (word is "permanent" or "permanents") plural = word.EndsWith('s');
                else if (word is "white" or "blue" or "black" or "red" or "green") Read(word, colors);
                else if (Read(word, supertypes)) { }
                else if (Read(word, types)) plural = false;
                else if (word.EndsWith('s') && Read(word[..^1], types)) plural = true;
                else if (IrregularPlurals.TryGetValue(word, out var one) && Read(one, subtypes)) plural = true;
                else if (Read(word, subtypes)) plural = SameInBothNumbers.Contains(word) ? null : false;
                else if (word.EndsWith('s') && Read(word[..^1], subtypes)) plural = true;
                else return null;
            }
            alternatives.Add(new Alternative(supertypes, types, subtypes, excludedSubtypes, token, colors, plural));
        }
        return alternatives.Count == 0 ? null : new PermanentNoun(text, alternatives);
    }

    private static readonly string[] OrWords = [" and/or ", " or "];

    private static bool Read<T>(string word, List<T> into) where T : struct, Enum
    {
        if (!word.All(char.IsLetter) || !Enum.TryParse<T>(word, ignoreCase: true, out var value)) return false;
        into.Add(value);
        return true;
    }
}

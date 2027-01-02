using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The kind a player is told to sacrifice (CR 205, 111.1, 701.21a): "creature", "nontoken creature", "non-Vampire
/// creature", "nonbasic land", "monocolored creature", "attacking or blocking creature", "artifact, creature, or land",
/// "artifact creature", in the singular and the plural, without its article. The words before the head apply to every
/// head of a list. One table each way, so that whatever is read is written back the same.
/// </summary>
internal static class SacrificeNounWords
{
    private static readonly (string Word, ObjectFilter What)[] Modifiers =
    [
        ("attacking or blocking", ObjectFilter.Attacking | new ObjectFilter.Blocking()),
        ("nontoken", !ObjectFilter.Token),
        ("nonland", !ObjectFilter.Is(CardType.Land)),
        ("nonartifact", !ObjectFilter.Is(CardType.Artifact)),
        ("nonbasic", !ObjectFilter.Is(CardSupertype.Basic)),
        ("monocolored", ObjectFilter.Monocolored),
        ("multicolored", ObjectFilter.Multicolored),
        ("untapped", !ObjectFilter.Tapped),
        ("attacking", ObjectFilter.Attacking),
        ("artifact", ObjectFilter.Is(CardType.Artifact)),
    ];

    private const string NonSubtype = "non-";

    private static readonly (string Singular, string Plural, ObjectFilter What)[] Heads =
    [
        ("creature token", "creature tokens", ObjectFilter.Is(CardType.Creature) & ObjectFilter.Token),
        ("permanent", "permanents", ObjectFilter.Any),
        ("creature", "creatures", ObjectFilter.Is(CardType.Creature)),
        ("artifact", "artifacts", ObjectFilter.Is(CardType.Artifact)),
        ("enchantment", "enchantments", ObjectFilter.Is(CardType.Enchantment)),
        ("land", "lands", ObjectFilter.Is(CardType.Land)),
        ("planeswalker", "planeswalkers", ObjectFilter.Is(CardType.Planeswalker)),
        ("token", "tokens", ObjectFilter.Token),
    ];

    /// <summary>The filter of <paramref name="words"/>, or null. Only words <see cref="Print"/> writes back are read.</summary>
    internal static ObjectFilter? Read(string words, bool plural)
    {
        var rest = words;
        var said = new List<ObjectFilter>();
        while (TakeModifier(ref rest) is { } modifier) said.Add(modifier);
        if (ReadHeads(rest, plural) is not { } filter) return plural ? null : ReadShared(words);
        for (var i = said.Count - 1; i >= 0; i--)
            filter = filter == ObjectFilter.Any ? said[i] : said[i] & filter;
        return Print(filter, plural) == words ? filter : null;
    }

    // Any other noun of the shared reader that describes the permanent alone: "a creature with flying".
    private static ObjectFilter? ReadShared(string words)
    {
        var noun = $"{SliceInfo.Article(words)} {words}";
        return PermanentNounFamily.ReadWords(noun) is { } filter && PermanentNounFamily.Print(filter) == noun
            && LiveDefinition.Supports(filter) && LiveDefinition.NeedsNoSource(filter) ? filter : null;
    }

    private static ObjectFilter? TakeModifier(ref string rest)
    {
        foreach (var (word, what) in Modifiers)
        {
            // "artifact" is a word before "creature" only; elsewhere it is a head.
            if (word == "artifact" && !rest.StartsWith("artifact creature", StringComparison.Ordinal)) continue;
            if (rest.Length > word.Length + 1 && rest.StartsWith(word, StringComparison.Ordinal)
                && (rest[word.Length] == ' ' || rest[word.Length] == ','))
            {
                rest = rest[(word.Length + 1)..].TrimStart();
                return what;
            }
        }
        if (rest.StartsWith(NonSubtype, StringComparison.Ordinal) && rest.IndexOf(' ') is var space and > 0
            && Subtype(rest[NonSubtype.Length..space]) is { } subtype)
        {
            rest = rest[(space + 1)..];
            return !ObjectFilter.Is(subtype);
        }
        return null;
    }

    private static CardSubtype? Subtype(string word) =>
        word.Length > 1 && char.IsUpper(word[0]) && Enum.TryParse<CardSubtype>(word, ignoreCase: false, out var subtype)
        && subtype.ToString() == word ? subtype : null;

    // "a, b, or c" and "a or b".
    private static ObjectFilter? ReadHeads(string words, bool plural)
    {
        var parts = words.Replace(", or ", ", ", StringComparison.Ordinal).Replace(" or ", ", ", StringComparison.Ordinal)
            .Split(", ");
        ObjectFilter? picked = null;
        foreach (var part in parts)
        {
            if (Head(part, plural) is not { } head || parts.Length > 1 && head == ObjectFilter.Any) return null;
            picked = picked is null ? head : picked | head;
        }
        return picked;
    }

    private static ObjectFilter? Head(string word, bool plural)
    {
        foreach (var (singular, many, what) in Heads)
            if (word == (plural ? many : singular)) return what;
        if (!plural) return Subtype(word) is { } subtype ? ObjectFilter.Is(subtype) : null;
        return word.Length > 1 && word[^1] == 's' && Subtype(word[..^1]) is { } several ? ObjectFilter.Is(several) : null;
    }

    /// <summary>The words of <paramref name="what"/>, or null for a filter these words do not print.</summary>
    internal static string? Print(ObjectFilter what, bool plural)
    {
        // The head wins: "an artifact" is no "artifact" before "permanent".
        if (PrintHeads(what, plural) is { } plain) return plain;
        var said = new List<string>();
        var rest = what;
        while (true)
        {
            if (rest is ObjectFilter.And and && ModifierWord(and.A, and.B) is { } modifier)
            {
                said.Add(modifier);
                rest = and.B;
                continue;
            }
            // "a nontoken permanent": the word before "permanent" is all that is left.
            if (rest != ObjectFilter.Any && ModifierWord(rest, ObjectFilter.Any) is { } alone)
            {
                said.Add(alone);
                rest = ObjectFilter.Any;
            }
            break;
        }
        if (said.Count > 0 && PrintHeads(rest, plural) is { } heads) return $"{string.Join(", ", said)} {heads}";
        return plural || PermanentNounFamily.Print(what) is not { } shared ? null
            : shared.StartsWith("a ", StringComparison.Ordinal) ? shared[2..]
            : shared.StartsWith("an ", StringComparison.Ordinal) ? shared[3..] : null;
    }

    private static string? ModifierWord(ObjectFilter filter, ObjectFilter before)
    {
        foreach (var (word, what) in Modifiers)
            if (filter == what)
                return word != "artifact" || before == ObjectFilter.Is(CardType.Creature) ? word : null;
        return filter is ObjectFilter.Not { A: ObjectFilter.HasCardSubtype subtype } ? NonSubtype + subtype.Subtype : null;
    }

    private static string? PrintHeads(ObjectFilter filter, bool plural)
    {
        foreach (var (singular, many, what) in Heads)
            if (filter == what) return plural ? many : singular;
        if (filter is ObjectFilter.HasCardSubtype one) return plural ? one.Subtype + "s" : one.Subtype.ToString();
        if (filter is not ObjectFilter.Or) return null;
        var parts = new List<string>();
        if (!Collect(filter, parts)) return null;
        return parts.Count == 2 ? $"{parts[0]} or {parts[1]}" : $"{string.Join(", ", parts[..^1])}, or {parts[^1]}";

        bool Collect(ObjectFilter node, List<string> into)
        {
            if (node is ObjectFilter.Or or) return Collect(or.A, into) && Collect(or.B, into);
            if (node == ObjectFilter.Any || PrintHeads(node, plural) is not { } word) return false;
            into.Add(word);
            return true;
        }
    }
}

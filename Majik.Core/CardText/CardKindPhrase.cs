using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText;

/// <summary>Whether the kinds of a card share the noun and the article (CR 205.2b).</summary>
public enum CardNounStyle { Shared, RepeatedNoun, RepeatedArticle }

/// <summary>The kind of card before the word "card", with its article: "a land", "a creature or land", "a permanent", "an
/// artifact, creature, or land". One or two kinds are <see cref="CostModifierFamily"/>'s words; a longer list prints with
/// commas, which that reader does not write. A card of any listed kind qualifies (CR 205.2b).</summary>
internal static class CardKindPhrase
{
    internal static CostSpellFilter? Read(string words)
    {
        var space = words.IndexOf(' ');
        if (space < 0) return null;
        var kinds = words[(space + 1)..];
        var filter = kinds.Contains(", ", StringComparison.Ordinal) ? ReadList(kinds) : CostModifierFamily.ReadCardWords(kinds);
        return filter is not null && Print(filter) == words ? filter : null;
    }

    internal static string Print(CostSpellFilter filter)
    {
        var kinds = new List<string>();
        Collect(filter, kinds);
        var words = kinds.Count >= 3 ? $"{string.Join(", ", kinds[..^1])}, or {kinds[^1]}" : CostModifierFamily.Print(filter);
        return $"{LineText.Article(words)} {words}";
    }

    internal static CostSpellFilter? ReadWords(string words) =>
        CostModifierFamily.ReadCardWords(words.Replace(" and/or ", " or ", StringComparison.Ordinal)
            .Replace(" and ", " or ", StringComparison.Ordinal));

    internal static CostSpellFilter? ReadTopNoun(string text)
    {
        if (Read(text) is { } kind) return kind;
        var comma = text.IndexOf(", ", StringComparison.Ordinal);
        var first = text.IndexOf(" non", StringComparison.Ordinal);
        return first >= 0 && comma > first && text.AsSpan(comma + 2).StartsWith("non", StringComparison.Ordinal)
            && ReadWords(text[(first + 4)..comma]) is CostSpellFilter.Type left
            && ReadWords(text[(comma + 5)..]) is CostSpellFilter.Type right
            ? new CostSpellFilter.Both(new CostSpellFilter.Except(left), new CostSpellFilter.Except(right)) : null;
    }

    // Battlefield nouns can qualify a permanent with a conjunction of exclusions.
    internal static CostSpellFilter? ReadEntryWords(string words, bool singular)
    {
        var noun = singular && words.IndexOf(' ') is var space && space > 0 ? words[(space + 1)..] : words;
        CostSpellFilter? read = null;
        foreach (var term in noun.Split(", ", StringSplitOptions.None))
        {
            var filter = ReadWords(term);
            if (filter is null && term.StartsWith("non", StringComparison.Ordinal))
            {
                var end = term.IndexOf(' ');
                var prefix = term.StartsWith("non-", StringComparison.Ordinal) ? 4 : 3;
                var excluded = end < 0 ? term[prefix..] : term[prefix..end];
                if (ReadWords(excluded) is { } excludedKind)
                {
                    filter = new CostSpellFilter.Except(excludedKind);
                    if (end >= 0)
                        filter = ReadWords(term[(end + 1)..]) is { } other ? new CostSpellFilter.Both(filter, other) : null;
                }
            }
            if (filter is null) return null;
            read = read is null ? filter : new CostSpellFilter.Both(read, filter);
        }
        return read is not null && PrintEntryWords(read, singular) == words ? read : null;
    }

    internal static string PrintEntryWords(CostSpellFilter filter, bool singular)
    {
        var noun = filter switch
        {
            CostSpellFilter.Both { Left: CostSpellFilter.Except left,
                Right: CostSpellFilter.Both { Left: CostSpellFilter.Except, Right: _ } right } =>
                $"{PrintBare(left)}, {PrintBare(right)}",
            CostSpellFilter.Either either => $"{PrintBare(either.Left)} and/or {PrintBare(either.Right)}",
            CostSpellFilter.Both { Left: CostSpellFilter.Except { Filter: CostSpellFilter.Subtype subtype }, Right: var right } =>
                $"non-{PrintBare(subtype)} {PrintBare(right)}",
            _ => PrintBare(filter),
        };
        return singular ? $"{LineText.Article(noun)} {noun}" : noun;
    }

    internal static string PrintBare(CostSpellFilter filter) => CostModifierFamily.Print(filter);

    internal static string PrintWords(CostSpellFilter filter, EffectDef.TopTake take) => (filter, take) switch
    {
        (CostSpellFilter.Both { Left: CostSpellFilter.Except left, Right: CostSpellFilter.Except right }, _) =>
            $"a {PrintBare(left)}, {PrintBare(right)}",
        (_, EffectDef.TopTake.Optional) => Print(filter),
        (CostSpellFilter.Either pair, _) =>
            $"{PrintBare(pair.Left)} {(take == EffectDef.TopTake.All ? "and" : "and/or")} {PrintBare(pair.Right)}",
        _ => PrintBare(filter),
    };

    internal static bool Matches(CostSpellFilter filter, ICard card)
    {
        IReadOnlySet<ManaColor>? colors = null;
        return filter.Matches(card, ref colors);
    }

    internal static bool CanWrite(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Type or CostSpellFilter.Subtype or CostSpellFilter.Supertype or CostSpellFilter.Color
            or CostSpellFilter.PermanentCard or CostSpellFilter.Historic or CostSpellFilter.Multicolored => true,
        CostSpellFilter.Both both => CanWrite(both.Left) && CanWrite(both.Right),
        CostSpellFilter.Either { UsesAnd: false } either => CanWrite(either.Left) && CanWrite(either.Right),
        _ => false,
    };

    internal static string? SourceIn(CostSpellFilter filter, DefinitionSourceWriter writer) => filter switch
    {
        CostSpellFilter.Type type => writer.Using("Majik.Core.Cards.Types", $"new CostSpellFilter.Type(CardType.{type.Value})"),
        CostSpellFilter.Subtype subtype =>
            writer.Using("Majik.Core.Cards.Types", $"new CostSpellFilter.Subtype(CardSubtype.{subtype.Value})"),
        CostSpellFilter.Supertype type =>
            writer.Using("Majik.Core.Cards.Types", $"new CostSpellFilter.Supertype(CardSupertype.{type.Value})"),
        CostSpellFilter.Color color =>
            writer.Using("Majik.Core.ValueObjects", $"new CostSpellFilter.Color(ManaColor.{color.Value})"),
        CostSpellFilter.Historic => "new CostSpellFilter.Historic()",
        CostSpellFilter.Except except when SourceIn(except.Filter, writer) is { } inner =>
            $"new CostSpellFilter.Except({inner})",
        CostSpellFilter.Both both
            when SourceIn(both.Left, writer) is { } left && SourceIn(both.Right, writer) is { } right =>
            $"new CostSpellFilter.Both({left}, {right})",
        CostSpellFilter.ManaValueAtMost bound => $"new CostSpellFilter.ManaValueAtMost({DefinitionLiterals.Number(bound.Maximum)})",
        CostSpellFilter.PermanentCard => "new CostSpellFilter.PermanentCard()",
        CostSpellFilter.Multicolored => "new CostSpellFilter.Multicolored()",
        CostSpellFilter.Either { UsesAnd: false } either
            when SourceIn(either.Left, writer) is { } left && SourceIn(either.Right, writer) is { } right =>
            $"new CostSpellFilter.Either({left}, {right}, UsesAnd: false)",
        _ => null,
    };

    private static CostSpellFilter? ReadList(string kinds)
    {
        var parts = kinds.Replace(", or ", ", ", StringComparison.Ordinal).Split(", ");
        CostSpellFilter? all = null;
        foreach (var part in parts)
        {
            if (CostModifierFamily.ReadCardWords(part) is not ({ } one and (CostSpellFilter.Type or CostSpellFilter.Subtype)))
                return null;
            all = all is null ? one : new CostSpellFilter.Either(all, one, UsesAnd: false);
        }

        return all;
    }

    private static void Collect(CostSpellFilter filter, List<string> kinds)
    {
        if (filter is CostSpellFilter.Either { UsesAnd: false } either)
        {
            Collect(either.Left, kinds);
            Collect(either.Right, kinds);
        }
        else
        {
            kinds.Add(CostModifierFamily.Print(filter));
        }
    }
}

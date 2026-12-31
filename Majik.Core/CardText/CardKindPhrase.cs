using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText;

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

    internal static string PrintBare(CostSpellFilter filter) => CostModifierFamily.Print(filter);

    internal static string PrintWords(CostSpellFilter filter, EffectDef.TopTake take) => (filter, take) switch
    {
        (CostSpellFilter.Both { Left: CostSpellFilter.Except left, Right: CostSpellFilter.Except right }, _) =>
            $"a {PrintBare(left)}, {PrintBare(right)}",
        (_, EffectDef.TopTake.Optional or EffectDef.TopTake.Required) => Print(filter),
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

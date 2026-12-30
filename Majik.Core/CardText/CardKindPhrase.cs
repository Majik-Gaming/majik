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

    internal static bool Matches(CostSpellFilter filter, ICard card)
    {
        IReadOnlySet<ManaColor>? colors = null;
        return filter.Matches(card, ref colors);
    }

    internal static string? SourceIn(CostSpellFilter filter, DefinitionSourceWriter writer) => filter switch
    {
        CostSpellFilter.Type type => writer.Using("Majik.Core.Cards.Types", $"new CostSpellFilter.Type(CardType.{type.Value})"),
        CostSpellFilter.Subtype subtype =>
            writer.Using("Majik.Core.Cards.Types", $"new CostSpellFilter.Subtype(CardSubtype.{subtype.Value})"),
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

using Majik.Core.Cards.Types;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The kinds of card "unless you discard a [kind] card" names, a closed list, read and written both ways. A card in
/// hand is judged by the filter itself (CR 109.2a, 205).</summary>
internal static class DiscardKind
{
    private static readonly (string Words, ObjectFilter Filter)[] Kinds =
    [
        ("an artifact card", ObjectFilter.Is(CardType.Artifact)),
        ("a creature card", ObjectFilter.Is(CardType.Creature)),
        ("an enchantment card", ObjectFilter.Is(CardType.Enchantment)),
        ("a land card", ObjectFilter.Is(CardType.Land)),
        ("a basic land card", ObjectFilter.Is(CardSupertype.Basic) & ObjectFilter.Is(CardType.Land)),
        ("an instant or sorcery card", ObjectFilter.Is(CardType.Instant) | ObjectFilter.Is(CardType.Sorcery)),
    ];

    internal static ObjectFilter? Read(ReadOnlySpan<char> words)
    {
        foreach (var kind in Kinds)
            if (words.SequenceEqual(kind.Words)) return kind.Filter;
        return null;
    }

    internal static string? Words(ObjectFilter filter)
    {
        foreach (var kind in Kinds)
            if (kind.Filter == filter) return kind.Words;
        return null;
    }
}

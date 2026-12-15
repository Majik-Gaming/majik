using Majik.Core.Cards.Types;

namespace Majik.Core.Cards;

/// <summary>
/// The cards a player was dealt, as their owner knows them: their own list,
/// written down as the game is built. It holds what the cards print, never
/// where they are, and it does not change, so a copy of the game shares it.
/// Read through <see cref="SeatLibrary"/>.
/// </summary>
internal sealed class DealtDeck
{
    internal readonly record struct Entry(Guid Id, bool IsLand, int ManaValue, CardSubtype[] Subtypes)
    {
        internal bool HasAny(IReadOnlyList<CardSubtype> subtypes)
        {
            if (subtypes.Count == 0) return true;
            for (var i = 0; i < subtypes.Count; i++)
                if (Array.IndexOf(Subtypes, subtypes[i]) >= 0) return true;
            return false;
        }
    }

    internal static readonly DealtDeck None = new([]);

    private readonly Entry[] _entries;
    private readonly IReadOnlyDictionary<Guid, int> _indexes;

    private DealtDeck(Entry[] entries)
    {
        _entries = entries;
        var indexes = new Dictionary<Guid, int>(entries.Length);
        for (var i = 0; i < entries.Length; i++) indexes[entries[i].Id] = i;
        _indexes = indexes;
    }

    internal static DealtDeck Of(IReadOnlyList<ICard> cards) => new(cards.Select(EntryFor).ToArray());

    // Include the seat's own reserve in the accounting: this deck and the sideboard
    // cards added now (never the ones an earlier call added: they are in it).
    // Cards still outside the game are marked separately, even if other cards are
    // hidden in exile.
    internal DealtDeck WithSideboard(IReadOnlyList<ICard> cards) =>
        new([.. _entries, .. cards.Select(EntryFor)]);

    // What the card prints, not what an effect on the battlefield has made of it.
    private static Entry EntryFor(ICard card) => card is Card printed
        ? new(card.InstanceId, printed.TypesForPrintInspection.Contains(CardType.Land),
            printed.ManaValueForPrintInspection, [.. printed.SubtypesForPrintInspection])
        : new(card.InstanceId, CurrentTypes.HasType(card, CardType.Land),
            Rules.SpellManaValue.Of(card), [.. CurrentTypes.Subtypes(card)]);

    internal int Count => _entries.Length;

    internal Entry this[int index] => _entries[index];

    internal int IndexOf(Guid id) => _indexes.TryGetValue(id, out var index) ? index : -1;
}

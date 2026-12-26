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
    internal readonly record struct Entry(Guid Id, bool IsLand, int ManaValue, CardSubtype[] Subtypes, IReadOnlyList<string> Names)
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
    internal DealtDeck WithSideboard(IEnumerable<ICard> added) =>
        new([.. _entries, .. added.Select(EntryFor)]);

    // What the card prints, not what an effect on the battlefield has made of it.
    private static Entry EntryFor(ICard card) => card is Card printed
        ? new(card.InstanceId, printed.TypesForPrintInspection.Contains(CardType.Land),
            printed.ManaValueForPrintInspection, [.. printed.SubtypesForPrintInspection], CardNames.Printed(card).ToList())
        : new(card.InstanceId, CurrentCharacteristics.HasType(card, CardType.Land),
            Rules.SpellManaValue.Of(card), [.. CurrentCharacteristics.Subtypes(card)], CardNames.Printed(card).ToList());

    /// <summary>The same list for a copy of a game that renames its identities
    /// (<see cref="Simulation.SeatCanonicalForm"/>): each card by its new name, in an order that follows from
    /// what they print and are called now, not from the order the list was written in.</summary>
    internal DealtDeck Renamed(Func<Guid, Guid> name)
    {
        var entries = Array.ConvertAll(_entries, entry => entry with { Id = name(entry.Id) });
        Array.Sort(entries, static (a, b) =>
        {
            var by = a.IsLand.CompareTo(b.IsLand);
            if (by == 0) by = a.ManaValue.CompareTo(b.ManaValue);
            if (by == 0) by = a.Subtypes.AsSpan().SequenceCompareTo(b.Subtypes);
            return by != 0 ? by : a.Id.CompareTo(b.Id);
        });
        return new(entries);
    }

    internal int Count => _entries.Length;

    internal Entry this[int index] => _entries[index];

    internal int IndexOf(Guid id) => _indexes.TryGetValue(id, out var index) ? index : -1;
}

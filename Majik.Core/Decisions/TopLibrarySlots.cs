using Majik.Core.Cards;

namespace Majik.Core.Decisions;

/// <summary>Distinct-card assignment to the printed alternative slots. An occupied slot can be reassigned
/// so that a card with several types never consumes the only slot another card can fill (CR 205.2b).</summary>
internal sealed class TopLibrarySlots
{
    private readonly int _count;
    private readonly Dictionary<ICard, int> _matches = new(ReferenceEqualityComparer.Instance);

    internal TopLibrarySlots(IReadOnlyList<ICard> shown, int count, Func<int, ICard, bool> matches)
    {
        _count = count;
        foreach (var card in shown)
        {
            var mask = 0;
            for (var slot = 0; slot < count; slot++)
                if (matches(slot, card)) mask |= 1 << slot;
            if (mask != 0) _matches.Add(card, mask);
        }
    }

    internal bool Includes(ICard card) => _matches.ContainsKey(card);

    internal IReadOnlyList<ICard> Take(IEnumerable<ICard> ranked, int maximum)
    {
        var assigned = new int[_count];
        var picked = new List<ICard>(_count);
        foreach (var card in ranked)
        {
            if (picked.Count >= maximum) break;
            var visited = 0;
            if (_matches.TryGetValue(card, out var mask) && Assign(mask, ref visited)) picked.Add(card);
        }
        return picked;

        bool Assign(int mask, ref int visited)
        {
            while ((mask & ~visited) != 0)
            {
                var slot = System.Numerics.BitOperations.TrailingZeroCount((uint)(mask & ~visited));
                visited |= 1 << slot;
                if (assigned[slot] != 0 && !Assign(assigned[slot], ref visited)) continue;
                assigned[slot] = mask;
                return true;
            }
            return false;
        }
    }

    internal DecisionCheck Check<T>(IReadOnlyList<T> chosen) =>
        Take(chosen.OfType<ICard>(), _count).Count == chosen.Count ? DecisionCheck.Legal
            : DecisionCheck.Illegal("Each selected card must fill a different printed role.");
}

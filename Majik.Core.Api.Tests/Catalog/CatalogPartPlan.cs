using System.Numerics;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>Orders unwitnessed readings by the cards whose last missing reading they cover.</summary>
internal static class CatalogPartPlan
{
    internal sealed record Part(string Id, int Finishes, int Total, int Alone);

    internal sealed record Plan(IReadOnlyList<Part> Parts, IReadOnlyDictionary<string, int> RowRanks);

    private const int PlannedParts = 2_000;

    internal static Plan Build(IEnumerable<CatalogUnlocks.Card> refused, int lookaheadLimit = PlannedParts)
    {
        var cards = refused.Where(c => !c.Held && !c.NeedsDefinition && !c.NeedsWiring && c.Missing.Count > 0).ToArray();
        var ids = cards.SelectMany(c => c.Missing).Distinct(StringComparer.Ordinal)
            .OrderBy(id => id, StringComparer.Ordinal).ToArray();
        var index = ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i, StringComparer.Ordinal);
        var plan = new Planner(ids, cards.Select(c => c.Missing.Select(id => index[id]).ToArray()).ToArray());
        var parts = plan.Order(lookaheadLimit);

        var ranks = parts.Select((p, i) => (p.Id, Rank: i + 1)).ToDictionary(p => p.Id, p => p.Rank, StringComparer.Ordinal);
        var rowRanks = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var card in cards)
            foreach (var line in card.OpenLines)
                foreach (var row in line.Rows)
                    foreach (var id in row.Nodes)
                    {
                        var rank = ranks[id];
                        if (rank < rowRanks.GetValueOrDefault(row.Unit, int.MaxValue))
                            rowRanks[row.Unit] = rank;
                    }
        return new Plan(parts, rowRanks);
    }

    private readonly record struct Pair(int First, int Second)
    {
        public static Pair Of(int first, int second) => first < second ? new(first, second) : new(second, first);
    }

    // IDs have ordinal indices. A priority queue dequeues the smallest priority.
    private readonly record struct Priority(int Gain, BigInteger Share, int First, int Second = -1) : IComparable<Priority>
    {
        public int CompareTo(Priority other)
        {
            var gain = other.Gain.CompareTo(Gain);
            if (gain != 0) return gain;
            var share = other.Share.CompareTo(Share);
            if (share != 0) return share;
            var first = First.CompareTo(other.First);
            return first != 0 ? first : Second.CompareTo(other.Second);
        }
    }

    private sealed class Planner
    {
        private readonly string[] _ids;
        private readonly int[][] _cards;
        private readonly int[] _remaining, _gain, _alone;
        private readonly BigInteger[] _weights, _share;
        private readonly bool[] _taken;
        private readonly List<int>[] _byPart;
        private readonly List<Pair>[] _byEndpoint;
        private readonly Dictionary<Pair, int> _shared = [];
        private readonly PriorityQueue<int, Priority> _singles = new();
        private readonly PriorityQueue<Pair, Priority> _pairs = new();
        private readonly HashSet<int> _changedParts = [];
        private readonly HashSet<Pair> _changedPairs = [];
        private readonly List<Part> _ordered;
        private int _total;

        public Planner(string[] ids, int[][] cards)
        {
            _ids = ids;
            _cards = cards;
            _remaining = cards.Select(c => c.Length).ToArray();
            _gain = new int[ids.Length];
            _share = new BigInteger[ids.Length];
            _taken = new bool[ids.Length];
            _byPart = new List<int>[ids.Length];
            _byEndpoint = new List<Pair>[ids.Length];
            _ordered = new List<Part>(ids.Length);
            _weights = Weights(_remaining.Length == 0 ? 0 : _remaining.Max());

            for (var part = 0; part < ids.Length; part++)
            {
                _byPart[part] = [];
                _byEndpoint[part] = [];
            }
            for (var card = 0; card < cards.Length; card++)
            {
                var parts = cards[card];
                foreach (var part in parts)
                {
                    _byPart[part].Add(card);
                    _share[part] += _weights[parts.Length];
                }
                if (parts.Length == 1) _gain[parts[0]]++;
                if (parts.Length == 2) AddPair(parts[0], parts[1]);
            }
            _alone = (int[])_gain.Clone();
            for (var part = 0; part < ids.Length; part++) _singles.Enqueue(part, Single(part));
            Refresh();
        }

        // A common denominator makes equal sums of 1/remaining compare exactly.
        private static BigInteger[] Weights(int max)
        {
            var denominator = BigInteger.One;
            for (var size = 2; size <= max; size++)
                denominator = denominator / BigInteger.GreatestCommonDivisor(denominator, size) * size;
            var weights = new BigInteger[max + 1];
            for (var size = 1; size <= max; size++) weights[size] = denominator / size;
            return weights;
        }

        public List<Part> Order(int limit)
        {
            while (_ordered.Count < Math.Min(limit, _ids.Length))
            {
                var first = BestSingle();
                var second = -1;
                if (_ordered.Count + 1 < limit && TryBestPair(out var pair, out var score)
                    && score.Gain > 2 * _gain[first])
                {
                    (first, second) = (pair.First, pair.Second);
                    if (Single(second).CompareTo(Single(first)) < 0) (first, second) = (second, first);
                }
                Take(first, updatePriorities: true);
                if (second >= 0) Take(second, updatePriorities: true);
                Refresh();
            }

            // The tail uses the original singleton counts. It still credits a card only at its last part.
            foreach (var part in Enumerable.Range(0, _ids.Length).Where(part => !_taken[part])
                         .OrderByDescending(part => _alone[part]).ThenBy(part => part))
                Take(part, updatePriorities: false);
            return _ordered;
        }

        private Priority Single(int part) => new(_gain[part], _share[part], part);

        private Priority Together(Pair pair) => new(
            _gain[pair.First] + _gain[pair.Second] + _shared[pair],
            _share[pair.First] + _share[pair.Second], pair.First, pair.Second);

        private bool Available(Pair pair) => !_taken[pair.First] && !_taken[pair.Second];

        private int BestSingle()
        {
            while (_singles.TryPeek(out var part, out var priority))
            {
                if (!_taken[part] && priority == Single(part)) return part;
                _singles.Dequeue();
            }
            throw new InvalidOperationException("No remaining reading has a priority.");
        }

        private bool TryBestPair(out Pair pair, out Priority priority)
        {
            while (_pairs.TryPeek(out pair, out priority))
            {
                if (Available(pair) && priority == Together(pair)) return true;
                _pairs.Dequeue();
            }
            return false;
        }

        private void AddPair(int first, int second)
        {
            var pair = Pair.Of(first, second);
            if (_shared.TryAdd(pair, 1))
            {
                _byEndpoint[first].Add(pair);
                _byEndpoint[second].Add(pair);
            }
            else _shared[pair]++;
            _changedPairs.Add(pair);
        }

        private void Take(int part, bool updatePriorities)
        {
            _taken[part] = true;
            var finishes = 0;
            foreach (var card in _byPart[part])
            {
                var left = --_remaining[card];
                if (left == 0) finishes++;
                else if (updatePriorities) Advance(card, left);
            }
            _ordered.Add(new Part(_ids[part], finishes, _total += finishes, _alone[part]));
        }

        private void Advance(int card, int left)
        {
            var change = _weights[left] - _weights[left + 1];
            var first = -1;
            foreach (var part in _cards[card])
            {
                if (_taken[part]) continue;
                _share[part] += change;
                _changedParts.Add(part);
                if (left == 1) _gain[part]++;
                if (left == 2)
                {
                    if (first < 0) first = part;
                    else AddPair(first, part);
                }
            }
        }

        private void Refresh()
        {
            foreach (var part in _changedParts)
            {
                if (_taken[part]) continue;
                _singles.Enqueue(part, Single(part));
                _changedPairs.UnionWith(_byEndpoint[part]);
            }
            foreach (var pair in _changedPairs)
                if (Available(pair)) _pairs.Enqueue(pair, Together(pair));
            _changedParts.Clear();
            _changedPairs.Clear();
        }
    }
}

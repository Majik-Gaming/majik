using Majik.Core.Cards;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// CR 702.51a — which mana of a cost each creature tapped for convoke pays:
/// {1}, or one mana of one of its colours. That is a coloured symbol, a half
/// of a hybrid symbol (CR 107.4e) or a Phyrexian symbol (CR 107.4f) of one of
/// its colours, never {C}, {S} or life. The one assignment for every place
/// that asks: the offer, what is left to pay, whether each creature pays one
/// mana, and the payment.
///
/// <para>A creature can often pay one of several symbols, and the caster
/// chooses. So the answer is every mana left there can be, with equal ones
/// counted once, not one chosen in a fixed colour order. The creatures are
/// taken in turn: one that can pay in none of the states left by those before
/// it pays nothing; otherwise only the states in which it pays are kept, so
/// as many creatures pay as can (an earlier one can then pay another symbol,
/// an augmenting path). The states are counts of the cost's symbols, so
/// their number depends on the cost and not on the number of creatures.</para>
/// </summary>
internal static class ConvokeAssignment
{
    /// <summary><paramref name="Paid"/> creatures each pay one mana, leaving
    /// one of <paramref name="Rests"/>: those with the fewest mana, then the
    /// fewest coloured symbols, then the earliest colours in WUBRG order
    /// paid, come first.</summary>
    internal readonly record struct Result(int Paid, IReadOnlyList<ManaCost> Rests);

    /// <summary>One object that pays for one mana: the colours it can pay
    /// (a bit for each of WUBRG) and whether it may pay for them at all. A
    /// creature tapped for convoke does (CR 702.51a); a card exiled for delve
    /// or an artifact tapped for improvise pays only plain generic mana (CR
    /// 702.66a, 702.126a).</summary>
    internal readonly record struct Payer(int Colours, bool Convokes)
    {
        /// <summary>A payer of generic mana only.</summary>
        internal static Payer Generic => new(0, false);
    }

    private static readonly ManaColor[] Colours =
        [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];

    // A state: the plain generic mana left, the five colours, then the count
    // of each distinct hybrid symbol and of each distinct Phyrexian symbol.
    private const int Generic = 0;
    private const int FirstColour = 1;
    private const int FirstHybrid = FirstColour + 5;

    internal static Result For(ManaCost total, IEnumerable<Permanent> creatures) =>
        For(total, creatures.Where(creature => creature != null).Select(PayerOf));

    /// <summary>What <paramref name="creature"/> pays when it is tapped for convoke.</summary>
    internal static Payer PayerOf(Permanent creature) => new(MaskOf(creature), true);

    /// <summary>The colours of <paramref name="total"/>'s symbols, as the bits of <see cref="Payer.Colours"/>.</summary>
    internal static int ColoursIn(ManaCost total)
    {
        var mask = 0;
        for (var i = 0; i < Colours.Length; i++)
        {
            var colour = Colours[i];
            var named = colour switch
            {
                ManaColor.White => total.White > 0,
                ManaColor.Blue => total.Blue > 0,
                ManaColor.Black => total.Black > 0,
                ManaColor.Red => total.Red > 0,
                _ => total.Green > 0,
            };
            if (named || total.HybridPips.Any(p => p.Color1 == colour || p.Color2 == colour)
                || total.PhyrexianPips.Select((c, at) => (c, at)).Any(t =>
                    t.c == colour || (t.at < total.PhyrexianPartners.Count && total.PhyrexianPartners[t.at] == colour)))
                mask |= 1 << i;
        }
        return mask;
    }

    /// <summary>The same assignment for payers that need not be creatures: a
    /// payer that does not convoke pays plain generic mana only, of the total as
    /// it was locked in (a {2/W} paid as {2} by a convoking creature leaves {1}
    /// that only convoke pays: delve and improvise are paid first, CR 601.2f-h).</summary>
    internal static Result For(ManaCost total, IEnumerable<Payer> payers)
    {
        payers = payers.OrderBy(payer => payer.Convokes ? 1 : 0);
        var hybrids = new List<HybridPip>();
        var phyrexian = new List<(ManaColor Color, ManaColor Partner)>();
        var states = new List<int[]> { Start(total, hybrids, phyrexian) };
        var paid = 0;
        var seen = new HashSet<int[]>(SameCounts.Instance);
        foreach (var payer in payers)
        {
            var next = new List<int[]>();
            seen.Clear();
            foreach (var state in states) Pay(state, payer, hybrids, phyrexian, seen, next);
            if (next.Count == 0) continue;
            states = next;
            paid++;
        }

        if (paid == 0) return new(0, [total]);
        states.Sort((a, b) => Compare(a, b, hybrids.Count));
        return new(paid, states.Select(state => CostOf(total, state, hybrids, phyrexian)).ToList());
    }

    /// <summary>
    /// The rests of <paramref name="rests"/> worth asking about: of two with the
    /// same hybrid and Phyrexian symbols and the same mana in all, whatever pays
    /// the one that asks more of a coloured symbol also pays the other (which
    /// has more plain generic mana instead), so only the latter is kept (and
    /// one of two equal ones). The order is kept. Rests that differ in a hybrid
    /// or Phyrexian symbol are never compared: a {2/W} takes one mana of {W} but
    /// two of anything else.
    /// </summary>
    internal static IReadOnlyList<ManaCost> Undominated(IReadOnlyList<ManaCost> rests)
    {
        ArgumentNullException.ThrowIfNull(rests);
        if (rests.Count < 2) return rests;
        var keep = new List<ManaCost>();
        foreach (var rest in rests)
        {
            if (keep.Any(kept => Asks(kept, rest))) continue;
            keep.RemoveAll(kept => Asks(rest, kept));
            keep.Add(rest);
        }
        return keep;

        // Whether paying `easier` takes no more than `harder` asks of every symbol.
        static bool Asks(ManaCost easier, ManaCost harder) =>
            easier.TotalValue == harder.TotalValue
            && easier.White <= harder.White && easier.Blue <= harder.Blue && easier.Black <= harder.Black
            && easier.Red <= harder.Red && easier.Green <= harder.Green
            && easier.HybridPips.Count == harder.HybridPips.Count && Within(easier.HybridPips, harder.HybridPips)
            && easier.PhyrexianPips.Count == harder.PhyrexianPips.Count
            && Within(easier.PhyrexianPips.Zip(Partners(easier)), harder.PhyrexianPips.Zip(Partners(harder)));

        static IEnumerable<ManaColor> Partners(ManaCost cost) =>
            cost.PhyrexianPips.Select((_, at) => at < cost.PhyrexianPartners.Count ? cost.PhyrexianPartners[at] : ManaColor.Generic);

        // The same symbols: every one of `easier`'s is one of `harder`'s, each used once.
        static bool Within<T>(IEnumerable<T> easier, IEnumerable<T> harder)
        {
            var left = harder.ToList();
            foreach (var symbol in easier)
            {
                var at = left.IndexOf(symbol);
                if (at < 0) return false;
                left.RemoveAt(at);
            }
            return true;
        }
    }

    private static int MaskOf(Permanent creature)
    {
        var mask = 0;
        var colours = creature.ActiveEffects?.EffectiveColors(creature) ?? CardColors.GetColors(creature);
        for (var i = 0; i < Colours.Length; i++)
            if (colours.Contains(Colours[i])) mask |= 1 << i;
        return mask;
    }

    private static bool Has(int colours, ManaColor color)
    {
        var i = Array.IndexOf(Colours, color);
        return i >= 0 && (colours & (1 << i)) != 0;
    }

    private static int[] Start(ManaCost total, List<HybridPip> hybrids, List<(ManaColor, ManaColor)> phyrexian)
    {
        var hybridCounts = Distinct(total.HybridPips, hybrids);
        var phyrexianCounts = Distinct(
            total.PhyrexianPips.Select((color, i) =>
                (color, i < total.PhyrexianPartners.Count ? total.PhyrexianPartners[i] : ManaColor.Generic)),
            phyrexian);
        return [total.PlainGeneric, total.White, total.Blue, total.Black, total.Red, total.Green,
            .. hybridCounts, .. phyrexianCounts];
    }

    private static List<int> Distinct<T>(IEnumerable<T> symbols, List<T> distinct)
    {
        var counts = new List<int>();
        foreach (var symbol in symbols)
        {
            var at = distinct.IndexOf(symbol);
            if (at < 0)
            {
                distinct.Add(symbol);
                counts.Add(1);
            }
            else
            {
                counts[at]++;
            }
        }
        return counts;
    }

    // Every state after a creature of these colours pays one mana of `state`.
    private static void Pay(int[] state, Payer payer, List<HybridPip> hybrids,
        List<(ManaColor Color, ManaColor Partner)> phyrexian, HashSet<int[]> seen, List<int[]> next)
    {
        if (state[Generic] > 0) Take(Generic, 0);
        if (!payer.Convokes) return;
        var colours = payer.Colours;
        for (var i = 0; i < Colours.Length; i++)
            if (state[FirstColour + i] > 0 && (colours & (1 << i)) != 0) Take(FirstColour + i, 0);
        for (var i = 0; i < hybrids.Count; i++)
        {
            if (state[FirstHybrid + i] == 0) continue;
            var pip = hybrids[i];
            if (Has(colours, pip.Color1) || Has(colours, pip.Color2)) Take(FirstHybrid + i, 0);
            // CR 107.4e — {2/W} paid as {2}: this creature pays one of the
            // two, and the other is generic mana from then on.
            if (pip.Color1 == ManaColor.Generic || pip.Color2 == ManaColor.Generic)
                Take(FirstHybrid + i, Math.Max(1, pip.GenericAlternative) - 1);
        }
        for (var i = 0; i < phyrexian.Count; i++)
        {
            var at = FirstHybrid + hybrids.Count + i;
            if (state[at] > 0 && (Has(colours, phyrexian[i].Color) || Has(colours, phyrexian[i].Partner))) Take(at, 0);
        }

        void Take(int at, int genericLeft)
        {
            var after = (int[])state.Clone();
            after[at]--;
            after[Generic] += genericLeft;
            if (seen.Add(after)) next.Add(after);
        }
    }

    // The order of the mana left: what any payer of a later one in the list
    // could pay comes first where one of them includes the other.
    private static int Compare(int[] a, int[] b, int hybridCount)
    {
        var byTotal = a.Sum().CompareTo(b.Sum());
        if (byTotal != 0) return byTotal;
        var byColour = Constraint(a).CompareTo(Constraint(b));
        if (byColour != 0) return byColour;
        for (var i = FirstColour; i < a.Length; i++)
        {
            var bySymbol = a[i].CompareTo(b[i]);
            if (bySymbol != 0) return bySymbol;
        }
        return a[Generic].CompareTo(b[Generic]);

        // A coloured symbol takes one colour of mana; a hybrid or Phyrexian
        // one takes more than that.
        int Constraint(int[] state)
        {
            var weight = 0;
            for (var i = FirstColour; i < state.Length; i++) weight += state[i] * (i < FirstHybrid ? 2 : 1);
            return weight;
        }
    }

    private static ManaCost CostOf(ManaCost total, int[] state, List<HybridPip> hybrids,
        List<(ManaColor Color, ManaColor Partner)> phyrexian)
    {
        var hybrid = new List<HybridPip>();
        for (var i = 0; i < hybrids.Count; i++)
            for (var n = 0; n < state[FirstHybrid + i]; n++) hybrid.Add(hybrids[i]);
        var pips = new List<ManaColor>();
        var partners = new List<ManaColor>();
        for (var i = 0; i < phyrexian.Count; i++)
        {
            for (var n = 0; n < state[FirstHybrid + hybrids.Count + i]; n++)
            {
                pips.Add(phyrexian[i].Color);
                partners.Add(phyrexian[i].Partner);
            }
        }
        return total.WithSymbols(state[Generic], state[1], state[2], state[3], state[4], state[5], hybrid, pips, partners);
    }

    private sealed class SameCounts : IEqualityComparer<int[]>
    {
        internal static readonly SameCounts Instance = new();

        public bool Equals(int[]? x, int[]? y) => x.AsSpan().SequenceEqual(y);

        public int GetHashCode(int[] counts)
        {
            var hash = new HashCode();
            foreach (var count in counts) hash.Add(count);
            return hash.ToHashCode();
        }
    }
}

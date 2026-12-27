using Majik.Core.ValueObjects;

namespace Majik.Core.Mana;

/// <summary>
/// #4455 — the default choice of which units in a pool pay a cost (CR 106.6,
/// 601.2h — the payer chooses; until a payment names its units, step 7.2, this
/// chooses for them). Every payment spends through it
/// (<see cref="Players.Player.PayManaUnderSpendContext"/>). In order:
/// <list type="number">
/// <item>mana whose rider applies to the spell being paid for (Cavern of
/// Souls for its creature type, Arena of Glory's exert mana for a creature);</item>
/// <item>mana with no rider: restricted mana that may pay this goes before
/// flexible mana of any colour, and restricted units before plain ones of the
/// same colour. Unrestricted mana that outlasts the step (Birgi's, firebending)
/// goes after mana that empties as the step ends, and mana that stays for the
/// turn after mana that stays for the combat (CR 500.5);</item>
/// <item>mana whose rider does nothing here (the exert mana for an instant or
/// an ability), only when nothing else can pay.</item>
/// </list>
/// Restricted mana the spend does not permit never pays.
/// </summary>
internal static class ManaUnitSelection
{
    /// <summary>The types of mana, in the order a generic cost takes them.</summary>
    private static readonly ManaColor[] Types =
    [
        ManaColor.Colorless, ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green,
    ];

    private static readonly (ManaColor Type, bool Snow)[] Classes =
        Types.SelectMany(type => new[] { (type, true), (type, false) }).ToArray();

    /// <summary>How a permitted unit ranks for one spend; the lower is spent first.</summary>
    private enum Rank
    {
        /// <summary>Its rider applies to the spell.</summary>
        Wanted,
        /// <summary>No rider, restricted: it has fewer other uses.</summary>
        Restricted,
        /// <summary>No rider, no restriction, empties with the step.</summary>
        Plain,
        /// <summary>No rider, no restriction, stays until end of combat.</summary>
        LastsCombat,
        /// <summary>No rider, no restriction, stays until end of turn.</summary>
        LastsTurn,
        /// <summary>Its rider would be wasted here.</summary>
        Unwanted,
    }

    /// <summary>
    /// The units of <paramref name="pool"/> that pay <paramref name="cost"/>
    /// for <paramref name="spend"/>, or <c>null</c> when the mana the spend
    /// permits cannot pay it. Changes nothing.
    /// </summary>
    public static IReadOnlyList<ManaUnit>? Select(ManaPool pool, ManaCost cost, ManaSpendContext spend)
    {
        var spentOn = spend.Spell;
        var ranked = new List<(ManaUnit Unit, Rank Rank)>(pool.Units.Length);
        foreach (var unit in pool.Units)
        {
            if (unit.CanSpendOn(spend)) ranked.Add((unit, RankOf(unit, spentOn)));
        }

        var offered = ManaPool.CountOf(ranked.Select(r => r.Unit));
        if (!offered.CanPay(cost)) return null;

        // Hold back what the cost does not need, the least wanted first: mana
        // whose rider would be wasted, then mana that would be kept longest,
        // then flexible mana, then restricted mana. Snow mana and other mana
        // of a type are held back apart (CR 107.4h), snow mana first.
        var free = offered;
        foreach (var (type, snow) in Classes) HoldBack(type, snow, Count(type, snow, Rank.Unwanted));
        foreach (var (type, snow) in Classes) HoldBack(type, snow, Count(type, snow, Rank.LastsTurn));
        foreach (var (type, snow) in Classes) HoldBack(type, snow, Count(type, snow, Rank.LastsCombat));
        UseFirst((type, snow) => Count(type, snow, Rank.Wanted) + Count(type, snow, Rank.Restricted));
        UseFirst((type, snow) => Count(type, snow, Rank.Wanted));

        var rest = free.Pay(cost).NewPool;
        var spent = new List<ManaUnit>();
        foreach (var type in Types)
        {
            foreach (var snow in new[] { false, true })
            {
                var count = Of(free, type, snow) - Of(rest, type, snow);
                if (count <= 0) continue;
                spent.AddRange(ranked.Where(r => r.Unit.Color == type && r.Unit.Snow == snow)
                    .OrderBy(r => r.Rank).Take(count).Select(r => r.Unit));
            }
        }
        return spent;

        static int Of(ManaCounts counts, ManaColor type, bool snow) =>
            snow ? counts.Snow(type) : counts[type] - counts.Snow(type);

        int Count(ManaColor type, bool snow, Rank rank)
        {
            var n = 0;
            foreach (var r in ranked)
            {
                if (r.Rank == rank && r.Unit.Color == type && r.Unit.Snow == snow) n++;
            }
            return n;
        }

        // Keep only the first-choice units of each type free, as far as the
        // cost can still be paid.
        void UseFirst(Func<ManaColor, bool, int> first)
        {
            if (Classes.Sum(c => first(c.Type, c.Snow)) == 0) return;
            foreach (var (type, snow) in Classes) HoldBack(type, snow, Of(free, type, snow) - first(type, snow));
        }

        void HoldBack(ManaColor type, bool snow, int atMost)
        {
            for (var held = 0; held < atMost && Of(free, type, snow) > 0; held++)
            {
                var without = snow ? free.WithoutOneSnow(type) : free.Without(type, 1);
                if (!without.CanPay(cost)) return;
                free = without;
            }
        }
    }

    /// <summary>
    /// CR 601.2g-h — whether the permitted units of <paramref name="pool"/> can
    /// pay <paramref name="cost"/> with different amounts of mana from
    /// Treasures (CR 106.3), so which units pay is a choice that matters.
    /// </summary>
    internal static bool TreasureSpendVaries(ManaPool pool, ManaCost cost, ManaSpendContext spend) =>
        MarkedSpendVaries(pool, cost, spend, static unit => unit.Treasure);

    /// <summary>CR 601.2h. Can the player choose how much mana to keep for the rest of the turn?</summary>
    internal static bool TurnManaSpendVaries(ManaPool pool, ManaCost cost, ManaSpendContext spend) =>
        MarkedSpendVaries(pool, cost, spend, static unit => unit.Lasts == ManaDuration.Turn);

    private static bool MarkedSpendVaries(ManaPool pool, ManaCost cost, ManaSpendContext spend, Func<ManaUnit, bool> marked)
    {
        if (cost.IsZero) return false;
        var any = false;
        foreach (var unit in pool.Units)
        {
            if (!marked(unit)) continue;
            any = true;
            break;
        }
        if (!any) return false;

        var flagged = new List<ManaUnit>();
        var others = new List<ManaUnit>();
        foreach (var unit in pool.Units)
        {
            if (unit.CanSpendOn(spend)) (marked(unit) ? flagged : others).Add(unit);
        }
        // A two-brid symbol can take one unit or two even when all available mana is marked.
        if (flagged.Count == 0) return false;
        var resolutions = cost.HybridResolutions();
        if (others.Count == 0 && resolutions.Count == 1) return false;
        var fewestFirst = others.Concat(flagged);
        var mostFirst = flagged.Concat(others);
        var fewest = int.MaxValue;
        var most = -1;
        foreach (var plain in resolutions)
        {
            if (MarkedUnitsOfPayment(fewestFirst, plain, marked) is not { } low) continue;
            fewest = Math.Min(fewest, low);
            most = Math.Max(most, MarkedUnitsOfPayment(mostFirst, plain, marked)!.Value);
        }
        return most > fewest;
    }

    // The units that can each pay their own symbol of a cost form a matroid, so
    // taking them in order while they still can gives a payment with the most
    // of those taken first. Null when the units pay no such cost.
    private static int? MarkedUnitsOfPayment(IEnumerable<ManaUnit> ordered, ManaCost plain, Func<ManaUnit, bool> marked)
    {
        Span<int> pips = [plain.Colorless, plain.White, plain.Blue, plain.Black, plain.Red, plain.Green];
        Span<int> other = stackalloc int[pips.Length];
        Span<int> snow = stackalloc int[pips.Length];
        var taken = 0;
        var markedTaken = 0;
        foreach (var unit in ordered)
        {
            var type = Array.IndexOf(Types, unit.Color);
            var counts = unit.Snow ? snow : other;
            counts[type]++;
            // Mana over its type's symbols pays generic; snow mana may pay {S} too (CR 107.4h).
            var overOther = 0;
            var overSnow = 0;
            for (var i = 0; i < pips.Length; i++)
            {
                overOther += Math.Max(0, other[i] - pips[i]);
                overSnow += Math.Max(0, snow[i] - Math.Max(0, pips[i] - other[i]));
            }
            if (overOther > plain.PlainGeneric || overOther + overSnow > plain.PlainGeneric + plain.Snow)
            {
                counts[type]--;
                continue;
            }
            taken++;
            if (marked(unit)) markedTaken++;
        }
        return taken == plain.TotalValue ? markedTaken : null;
    }

    // Try the usual selection first. For activation costs the choice may
    // affect a later payment. Enumerate other legal multisets only on demand.
    // With anySource, unrestricted units alike but for the object that made
    // them (and whether it was a Treasure) are one choice, for a search that
    // does not ask whose mana it spent.
    internal static IEnumerable<IReadOnlyList<ManaUnit>> Payments(ManaPool pool, ManaCost cost, ManaSpendContext spend,
        bool anySource = false, Func<bool>? canContinue = null)
    {
        if (Select(pool, cost, spend) is not { } preferred) yield break;
        yield return preferred;
        var units = pool.Units.Where(u => u.CanSpendOn(spend)).ToArray();
        var picked = new List<ManaUnit>();
        foreach (var plain in cost.HybridResolutions())
        foreach (var payment in Pick(plain, 0))
            yield return payment;

        IEnumerable<IReadOnlyList<ManaUnit>> Pick(ManaCost plain, int start)
        {
            int left = plain.TotalValue - picked.Count;
            if (left == 0)
            {
                if (ManaPool.CountOf(picked).CanPay(plain) && !picked.SequenceEqual(preferred))
                    yield return picked.ToArray();
                yield break;
            }
            var seen = new HashSet<ManaUnit>();
            for (var i = start; i <= units.Length - left; i++)
            {
                if (canContinue?.Invoke() == false) yield break;
                if (!seen.Add(anySource && units[i].Restriction is null ? units[i] with { Source = default, Treasure = false } : units[i])) continue;
                picked.Add(units[i]);
                foreach (var found in Pick(plain, i + 1)) yield return found;
                picked.RemoveAt(picked.Count - 1);
            }
        }
    }

    private static Rank RankOf(ManaUnit unit, Spells.ISpell? spentOn)
    {
        if (unit.Rider is not null) return unit.RiderAppliesTo(spentOn) ? Rank.Wanted : Rank.Unwanted;
        if (unit.Restriction is not null) return Rank.Restricted;
        return unit.Lasts switch
        {
            ManaDuration.Step => Rank.Plain,
            ManaDuration.Combat => Rank.LastsCombat,
            _ => Rank.LastsTurn,
        };
    }
}

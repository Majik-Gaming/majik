using System.Collections.Immutable;
using System.Numerics;
using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;
using static Majik.Core.Costs.ManaPaymentResolver;

namespace Majik.Core.Payments;

public static partial class Payment
{
    // CR 601.2f–h. Keep the locked symbols and the ordinary cost tier.
    // The planner minimizes activations for the better receipt. For example,
    // a third color can be worth a second tap when two red mana already float.
    internal static PaymentPlan? Propose(TotalCost cost, PaymentContext context, SearchLimitStatus? limit,
        out List<IManaAbility>? steps, PaymentPreference? preference, int? colorCap = null)
    {
        if (!TryPlan(cost, context, SourceChoice.Empty, out var original, out steps, limit)) return null;
        if (preference is not { } wish || original.Assignments.IsEmpty) return original;
        var match = cost.MatchWith(original.LifePips).ForPaymentBy(context.Payer);
        if (wish.Measure == PaymentMeasure.Treasure)
            return WithTreasure(cost, context, original, steps!, match);

        var actual = wish.Count(original);
        var target = wish.AtLeast ?? wish.Amounts?.Count ?? (wish.Measure == PaymentMeasure.Colors
            ? Math.Min(5, original.Assignments.Length) : original.Assignments.Length);
        if (colorCap is { } cap) target = Math.Min(target, cap);
        var capped = colorCap < Math.Min(5, original.Assignments.Length);
        var less = wish.AtMost is not null;
        if (less && actual <= wish.AtMost || !less && actual >= target && actual <= (colorCap ?? int.MaxValue)) return original;

        var wanted = wish.AtMost ?? target;
        var allowance = limit?.Prompt?.Part(1_200) ?? new PromptSearchBudget(1_200);
        var status = new SearchLimitStatus(allowance);
        var omittedAlternatives = false;
        var poolSettles = false;
        var baseline = steps!;
        var ranks = baseline.Select(CostRank).Where(rank => rank > 0).OrderDescending().ToArray();
        // A cap is hard. A printed "unless" is met at its threshold. For a
        // maximum, try successive counts until one can be paid.
        var lowest = less || capped && actual > wanted ? 0 : wish.AtLeast ?? actual + 1;
        for (var count = less ? wanted : target; count >= lowest && allowance.Remaining > 0; count--)
        {
            var alternatives = (less || capped ? AtMost(match, wish, count, exactColors: capped) : AtLeast(match, wish, count))
                .Distinct().Take(512).ToArray();
            if (alternatives.Length == 0) continue;
            omittedAlternatives |= alternatives.Length == 512;
            var goal = match.WithPlanningResolutions(alternatives);
            var payer = context.Payer;
            List<IManaAbility> selected = [];
            if (!payer.SpendablePool(cost.Spend).CanPay(goal))
            {
                // Mana that floats and pays is spent as before, although tapping instead could count more.
                if (baseline.Count == 0) poolSettles = true;
                if (poolSettles || !context.Search.TryAutoSelectSources(payer, goal, SourceChoice.Empty,
                        out var choice, context.Exclude, cost.Spend, status)) continue;
                selected = choice.Steps!.ToList();
            }
            if (!SameTier(ranks, selected)) continue;
            if (PoolAfter(payer, selected) is not { } pool
                || SelectAssignments(pool, goal, match, cost.Spend) is not { } assignments) continue;
            var plan = original with { Activations = selected.Select(a => UseOf(a, context.Layers)).ToImmutableArray(),
                Assignments = assignments };
            var result = wish.Count(plan);
            if (colorCap is { } bound && result > bound || (less ? result > count : result < count)) continue;
            steps = selected;
            ChargePreferenceBudget(limit?.Prompt, allowance, omittedAlternatives || poolSettles);
            return plan;
        }

        ChargePreferenceBudget(limit?.Prompt, allowance, omittedAlternatives || poolSettles);
        return original;
    }

    private static void ChargePreferenceBudget(PromptSearchBudget? parent, PromptSearchBudget share, bool omittedAlternatives)
    {
        if (parent is null) return;
        parent.Spend(share.Used);
        parent.PreferenceWasLimited |= omittedAlternatives || share.Stop.Reached || share.Remaining == 0;
    }

    private static bool SameTier(int[] original, List<IManaAbility> candidate)
    {
        var index = 0;
        foreach (var rank in candidate.Select(CostRank).Where(rank => rank > 0).OrderDescending())
            if (index == original.Length || rank > original[index++]) return false;
        return true;
    }

    private static IEnumerable<ManaCost> AtLeast(ManaCost match, PaymentPreference preference, int count)
    {
        foreach (var plain in match.HybridResolutions())
        {
            foreach (var wanted in WaysToCount(preference, count))
            {
                var converted = plain;
                var needed = 0;
                for (var i = 0; i < wanted.Length; i++)
                {
                    var type = (ManaColor)i;
                    var add = Math.Max(0, wanted[i] - Pips(plain, type));
                    needed += add;
                    if (needed > plain.PlainGeneric) break;
                    if (add > 0) converted = converted.Combine(ManaCost.OfType(type, add));
                }
                if (needed <= plain.PlainGeneric) yield return converted.WithGeneric(converted.Generic - needed);
            }
        }
    }

    // The mana of each color that a payment must spend for the spell to count this much, once for each way.
    private static IEnumerable<int[]> WaysToCount(PaymentPreference preference, int count)
    {
        var amounts = preference.Amounts;
        for (var mask = 1; mask < 1 << (amounts?.Count ?? 5); mask++)
        {
            if (preference.Measure is PaymentMeasure.Colors or PaymentMeasure.Amounts
                ? BitOperations.PopCount((uint)mask) != count
                : !BitOperations.IsPow2(mask) || preference.Color is { } color && mask != 1 << (int)color)
                continue;

            var wanted = new int[5];
            for (var i = 0; amounts is null ? i < 5 : i < amounts.Count; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                if (amounts is null) wanted[i] = preference.Measure == PaymentMeasure.Colors ? 1 : count;
                else
                    for (var c = 0; c < wanted.Length; c++) wanted[c] = Math.Max(wanted[c], Pips(amounts[i], (ManaColor)c));
            }
            yield return wanted;
        }
    }

    private static IEnumerable<ManaCost> AtMost(ManaCost match, PaymentPreference preference, int count, bool exactColors)
    {
        foreach (var plain in match.HybridResolutions())
        {
            var typed = 0;
            for (var i = 0; i < 5; i++)
                if (Pips(plain, (ManaColor)i) > 0) typed |= 1 << i;

            for (var mask = 0; mask < 32; mask++)
            {
                if (preference.Measure == PaymentMeasure.Colors
                    && ((mask & typed) != typed || BitOperations.PopCount((uint)mask) != count)) continue;
                if (preference.Measure != PaymentMeasure.Colors && mask != 31) continue;
                var price = plain.WithGeneric(plain.Generic - plain.PlainGeneric);
                var left = plain.PlainGeneric;
                if (exactColors)
                {
                    for (var i = 0; i < 5; i++)
                    {
                        if ((mask & ~typed & (1 << i)) == 0) continue;
                        price = price.Combine(ManaCost.OneOf((ManaColor)i));
                        left--;
                    }
                }
                if (left < 0) continue;
                foreach (var cost in Distribute(price, left, 0, mask)) yield return cost;
            }
        }

        IEnumerable<ManaCost> Distribute(ManaCost price, int left, int i, int mask)
        {
            if (left == 0 || i == 5)
            {
                yield return left == 0 ? price : price.Combine(ManaCost.OfType(ManaColor.Colorless, left));
                yield break;
            }
            if ((mask & (1 << i)) == 0)
            {
                foreach (var cost in Distribute(price, left, i + 1, mask)) yield return cost;
                yield break;
            }
            var type = (ManaColor)i;
            var allowed = preference.Measure == PaymentMeasure.MostOfAColor || preference.Color == type
                ? count - Pips(price, type) : left;
            for (var used = Math.Min(left, allowed); used >= 0; used--)
            {
                var next = used == 0 ? price : price.Combine(ManaCost.OfType(type, used));
                foreach (var cost in Distribute(next, left - used, i + 1, mask)) yield return cost;
            }
        }
    }

    internal static int Pips(ManaCost cost, ManaColor color) => color switch
    {
        ManaColor.White => cost.White,
        ManaColor.Blue => cost.Blue,
        ManaColor.Black => cost.Black,
        ManaColor.Red => cost.Red,
        ManaColor.Green => cost.Green,
        _ => cost.Colorless,
    };
}

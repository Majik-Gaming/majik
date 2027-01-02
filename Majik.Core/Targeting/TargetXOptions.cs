using System.Collections.Immutable;
using Majik.Core.Decisions;
using Majik.Core.Game;
using Majik.Core.Players.Agents;

namespace Majik.Core.Targeting;

/// <summary>CR 107.3, 601.2b–c: the values of X at which a target slot can be filled.</summary>
internal static class TargetXOptions
{
    internal readonly record struct Range(int Min, int Max, int Step = 1)
    {
        internal bool Contains(int x) => x >= Min && x <= Max && (x - Min) % Step == 0;

        public override string ToString() => Min == Max ? Min.ToString()
            : Step == 1 ? $"{Min}–{Max}" : $"{Min}–{Max} (every other value)";
    }

    internal static IReadOnlyList<object> Candidates(
        TargetRequest request, GameContext game, TargetChooser chooser)
    {
        var spec = request.Spec;
        if (spec.Filter is AnnouncedXSelector bounded) spec = spec with { Filter = bounded.Basis };
        return TargetEvaluator.Candidates(spec, game, chooser with { X = null });
    }

    internal static IReadOnlyList<Range> ForSlot(TargetRequest request, GameContext game, TargetChooser chooser,
        int minimum = 0, Func<object, bool>? use = null)
    {
        if (request.CountIsX || use is not null && request.MaximumQuantity == Definitions.QuantityDef.AnnouncedX)
        {
            var candidates = Candidates(request, game, chooser).Where(candidate => use?.Invoke(candidate) != false)
                .Distinct(ReferenceEqualityComparer.Instance).ToArray();
            var maximum = request.SameGraveyard ? TargetCandidateService.LargestGraveyard(candidates) : candidates.Length;
            return minimum <= maximum ? [new(minimum, maximum)] : [];
        }
        var required = use is null ? request.MinTargets : Math.Max(1, request.MinTargets);
        if (required == 0) return [new(minimum, int.MaxValue)];
        if (request.XComparison is not { } comparison) return [];
        var edges = new SortedDictionary<long, int>();
        foreach (var candidate in Candidates(request, game, chooser).Distinct(ReferenceEqualityComparer.Instance))
        {
            if (use?.Invoke(candidate) == false || comparison.MeasureOf(candidate) is not int value) continue;
            var (first, last) = comparison.Bounds(value);
            first = Math.Max(minimum, first);
            if (first > last) continue;
            edges[first] = edges.GetValueOrDefault(first) + 1;
            edges[last + 1] = edges.GetValueOrDefault(last + 1) - 1;
        }
        var ranges = new List<Range>();
        var count = 0;
        var start = 0L;
        foreach (var (at, change) in edges)
        {
            if (count >= required) ranges.Add(new((int)start, (int)(at - 1)));
            count += change;
            start = at;
        }
        return ranges;
    }

    // With a fixed target pool and cost modifiers, increasing generic X cannot
    // make a previously impossible payment possible (CR 601.2f–h).
    internal static Range? PayablePrefix(Range range, Func<int, bool> canPay)
    {
        if (!canPay(range.Min)) return null;
        var lo = 0;
        var hi = (range.Max - range.Min) / range.Step;
        while (lo < hi)
        {
            var middle = lo + (int)(((long)hi - lo + 1) / 2);
            if (canPay(range.Min + middle * range.Step)) lo = middle;
            else hi = middle - 1;
        }
        return range with { Max = range.Min + lo * range.Step };
    }

    internal static ChooseNumber Bound(ChooseNumber number, ImmutableArray<Range> ranges)
    {
        if (ranges.IsEmpty)
            throw new InvalidOperationException("No value of X has legal targets and a payable cost (CR 601.2b–c).");
        var minimum = ranges.Min(range => range.Min);
        var maximum = ranges.Max(range => range.Max);
        var continuous = ranges.Sum(range => ((long)range.Max - range.Min) / range.Step + 1)
            == (long)maximum - minimum + 1;
        return number with
        {
            Min = minimum,
            Max = maximum,
            Suggested = maximum,
            UseGivenBounds = true,
            CanPayAmount = x => ranges.Any(range => range.Contains(x)),
            Context = continuous ? number.Context
                : number.Context with { Prompt = $"Choose X ({string.Join(", ", ranges)})" },
        };
    }
}

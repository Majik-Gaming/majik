using FluentAssertions;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5564 — the mutation audit of every family, in cases of about <see cref="FamilyAudit.MutantsPerCase"/> mutants (a family's readings, cut in
/// order; a small family is one case), spread over <see cref="Count"/> classes. xUnit runs the cases of a class one after another and the
/// classes side by side, so one class would be as long as the audit was; a lane is a class, and the cases are shared out so that the
/// lanes take about the same time (the mutants each plays, which is what the audit's time follows). A family and its cases come from
/// the registry: there is no list of families here.
/// </summary>
public static class FamilyMutationLanes
{
    /// <summary>The number of lane classes, <see cref="FamilyMutationLane0"/> to <see cref="FamilyMutationLane3"/>: the cases of the audit run
    /// as many at a time as there are lanes (and cores). A fifth lane is a class of its own; the guard
    /// <c>EveryFamilyTheAuditsCheck_HasACase_...</c> fails until its rows are counted here.</summary>
    public const int Count = 4;

    /// <summary>A case: <see cref="Part"/> of <see cref="Of"/> of a family's readings, <see cref="Mutants"/> to play.</summary>
    internal sealed record Case(string Family, int Part, int Of, int Mutants);

    internal static IReadOnlyList<Case> CasesOf(AuditedFamily family)
    {
        var chunks = FamilyAudit.Chunks(family);
        return [.. chunks.Select((readings, i) => new Case(family.Id, i + 1, chunks.Count,
            readings.Sum(r => family.Proof!.Mutations(r).Count)))];
    }

    private static readonly Lazy<IReadOnlyList<IReadOnlyList<Case>>> Assigned = new(() =>
        Assign([.. FamilyAudit.Played(FamilyRegistry.Audited).SelectMany(CasesOf)], Count));

    /// <summary>The cases of one lane, as rows: the family, which part of its readings, and how many parts it has.</summary>
    public static TheoryData<string, int, int> Rows(int lane)
    {
        var rows = new TheoryData<string, int, int>();
        foreach (var c in Assigned.Value[lane]) rows.Add(c.Family, c.Part, c.Of);
        return rows;
    }

    /// <summary>Every case of every lane: what the guard that no family goes without one reads.</summary>
    internal static IReadOnlyList<Case> All => [.. Assigned.Value.SelectMany(lane => lane)];

    /// <summary>The cases in <paramref name="lanes"/> lanes, the largest first into the lane with the least so far (a case with no
    /// mutants still takes a place).</summary>
    internal static IReadOnlyList<IReadOnlyList<Case>> Assign(IReadOnlyList<Case> cases, int lanes)
    {
        var assigned = Enumerable.Range(0, lanes).Select(_ => new List<Case>()).ToArray();
        var load = new long[lanes];
        foreach (var c in cases.OrderByDescending(c => c.Mutants).ThenBy(c => c.Family, StringComparer.Ordinal).ThenBy(c => c.Part))
        {
            var lane = Array.IndexOf(load, load.Min());
            assigned[lane].Add(c);
            load[lane] += Math.Max(c.Mutants, 1);
        }

        foreach (var lane in assigned) lane.Sort(InOrder);
        return assigned;
    }

    private static int InOrder(Case a, Case b) => string.CompareOrdinal(a.Family, b.Family) is var byFamily && byFamily != 0 ? byFamily : a.Part.CompareTo(b.Part);

    /// <summary>One case of a family's mutation audit: its mutants are played and every one fails the check of its reading. The case
    /// prints its family, part, readings, mutants, seconds and allocation.</summary>
    internal static Task Audit(ITestOutputHelper output, string family, int part, int of) =>
        Audit(output, FamilyRegistry.Audited.Single(f => f.Id == family), part, of, FamilyAudit.MutantsPerCase);

    /// <summary>The same for a family given, and a size of case given (the test that a case plays its own readings, and no other, gives
    /// both).</summary>
    internal static async Task Audit(ITestOutputHelper output, AuditedFamily audited, int part, int of, int mutantsPerCase)
    {
        var family = audited.Id;
        var chunks = FamilyAudit.Chunks(audited, mutantsPerCase);
        chunks.Count.Should().Be(of, $"{family} has {chunks.Count} cases of readings now, not {of}: the row is stale");
        var readings = chunks[part - 1];
        var mutants = readings.Sum(r => audited.Proof!.Mutations(r).Count);
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        IReadOnlyList<AuditFailure> failures = [];

        // A case is under 30 s (#5564): the limit holds when benchmarks are asked for (MAJIK_BENCHMARKS=1, #5136), the time is always printed.
        // The allocation is that of the audit's own thread, where the games are played; a case that moved threads shows less, never more.
        await Benchmark.OnceAsync(TimeSpan.FromSeconds(30), async () => failures = await FamilyAudit.Survivors(audited, readings),
            elapsed => output.WriteLine($"{family}\tpart {part}/{of}\treadings {readings.Count}\tmutants {mutants}\t{elapsed.TotalSeconds:F1} s\t" +
                $"{GC.GetAllocatedBytesForCurrentThread() - allocated:N0} bytes allocated on this thread"));

        failures.Should().BeEmpty();
    }
}

// The lanes are classes so that xUnit runs them side by side (a theory's cases run one after another); each carries the same case.

[Trait("Category", "Guard")]
public sealed class FamilyMutationLane0(ITestOutputHelper output)
{
    public static TheoryData<string, int, int> Rows() => FamilyMutationLanes.Rows(0);

    [Theory]
    [MemberData(nameof(Rows))]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public Task EveryProof_FailsWhenItsReadingIsMutated(string family, int part, int of) =>
        FamilyMutationLanes.Audit(output, family, part, of);
}

[Trait("Category", "Guard")]
public sealed class FamilyMutationLane1(ITestOutputHelper output)
{
    public static TheoryData<string, int, int> Rows() => FamilyMutationLanes.Rows(1);

    [Theory]
    [MemberData(nameof(Rows))]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public Task EveryProof_FailsWhenItsReadingIsMutated(string family, int part, int of) =>
        FamilyMutationLanes.Audit(output, family, part, of);
}

[Trait("Category", "Guard")]
public sealed class FamilyMutationLane2(ITestOutputHelper output)
{
    public static TheoryData<string, int, int> Rows() => FamilyMutationLanes.Rows(2);

    [Theory]
    [MemberData(nameof(Rows))]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public Task EveryProof_FailsWhenItsReadingIsMutated(string family, int part, int of) =>
        FamilyMutationLanes.Audit(output, family, part, of);
}

[Trait("Category", "Guard")]
public sealed class FamilyMutationLane3(ITestOutputHelper output)
{
    public static TheoryData<string, int, int> Rows() => FamilyMutationLanes.Rows(3);

    [Theory]
    [MemberData(nameof(Rows))]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public Task EveryProof_FailsWhenItsReadingIsMutated(string family, int part, int of) =>
        FamilyMutationLanes.Audit(output, family, part, of);
}

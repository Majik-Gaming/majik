using System.Text.RegularExpressions;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>One test marked <see cref="ProvesFamilyAttribute"/>.</summary>
public sealed record ProofCell(string Family, Scenario Scenario, string Partition, string? Wording, string Test);

/// <summary>A family as the guards see it: its data, and its proof when it has one.</summary>
public sealed record AuditedFamily(string Id, FamilyInfo Info, ProofRunner? Proof, Type? ExpectedNodeType = null)
{
    internal bool HasMatchingProof => Proof is { } proof && (ExpectedNodeType is null || proof.NodeType == ExpectedNodeType);
}

public enum FailureKind
{
    MissingCell,
    CellIsNoRealGame,
    CellForUnknownFamily,
    CellForUnknownPartition,
    ExclusionWithoutRule,
    ExclusionCitesItem,
    ExclusionNotAllowed,
    ExcludedButProved,
    ThreeSeatsWordingMissing,
    ThreeSeatsWordingNotDeclared,
    NoProof,
    WrongNodeType,
    ReadingNotPlayed,
    ReadingWithoutPartition,
    ReadingFailsItsCheck,
    MissingPairProof,
    MutantSurvives,
    FieldNotMutated,
    RemovedLineSurvives,
}

public sealed record AuditFailure(string Family, FailureKind Kind, string Message)
{
    public override string ToString() => $"{Family}: {Kind}: {Message}";
}

/// <summary>
/// The logic of the first three guards of line-shape proof design 7.3, on data, so that the guard
/// tests run it over the discovered families and the fixture tests run it over families that are
/// deliberately wrong. Only a family proved by <see cref="ProofForm.Scenarios"/> is audited; a
/// whole-line family on per-card games (7.4) is listed in the report and not failed.
/// </summary>
public static partial class FamilyAudit
{
    private static readonly Scenario[] Required = [Scenario.Baseline, Scenario.ControlChange, Scenario.LastKnownInformation,
        Scenario.ThreeSeats, Scenario.Replacement, Scenario.Copy];

    /// <summary>What an exclusion's reason must start with: a rule of the Comprehensive Rules.</summary>
    [GeneratedRegex(@"^CR \d{3}(\.\d+[a-z]?)?")]
    private static partial Regex RuleStart();

    [GeneratedRegex(@"#\d+|open item|not implemented|nothing in the engine|engine (does|lacks|has no)", RegexOptions.IgnoreCase)]
    private static partial Regex NotARule();

    private static IEnumerable<AuditedFamily> Proved(IEnumerable<AuditedFamily> families) =>
        families.Where(f => f.Info.Form == ProofForm.Scenarios);

    /// <summary>The families <see cref="Readings"/> and <see cref="Mutations"/> play: the guard tests have one case for each, so a family
    /// added to the registry has a case, and a family the audits skip has none.</summary>
    public static IReadOnlyList<AuditedFamily> Played(IEnumerable<AuditedFamily> families) =>
        [.. Proved(families).Where(f => f.HasMatchingProof)];

    /// <summary>The families <see cref="LineRemovals"/> plays: those whose proof can play its frame without the printed line.</summary>
    public static IReadOnlyList<AuditedFamily> LineRemovable(IEnumerable<AuditedFamily> families) =>
        [.. families.Where(f => f.Proof is { SupportsLineRemoval: true })];

    // ── Guard 1: EveryFamily_IsProvedInEveryScenario ─────────────────────

    /// <summary>A scenario cell with no passing real-game test and no exclusion by rule; a partition with no
    /// cell; an exclusion with no rule, or one that cites an item; a cell that is no real game.</summary>
    public static IReadOnlyList<AuditFailure> Cells(
        IReadOnlyList<AuditedFamily> families, IReadOnlyList<ProofCell> cells, Func<string, (bool Real, string Why)> isRealGame)
    {
        var failures = new List<AuditFailure>();
        var known = families.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var cell in cells.Where(c => !known.Contains(c.Family)))
            failures.Add(new(cell.Family, FailureKind.CellForUnknownFamily, $"{cell.Test} proves no registered family"));

        foreach (var family in Proved(families))
        {
            var own = cells.Where(c => c.Family == family.Id).ToList();
            var partitions = family.Info.PartitionsOrDefault;
            if (family.Proof is null)
                failures.Add(new(family.Id, FailureKind.NoProof, "a family proved in the scenarios has an INodeProof"));
            else if (!family.HasMatchingProof)
                failures.Add(new(family.Id, FailureKind.WrongNodeType,
                    $"the proof runs on {family.Proof.NodeType.Name}; {family.Id} expects {family.ExpectedNodeType!.Name}"));

            foreach (var cell in own)
            {
                var (real, why) = isRealGame(cell.Test);
                if (!real) failures.Add(new(family.Id, FailureKind.CellIsNoRealGame, $"{cell.Test}: {why}"));
                var pair = cell.Partition.StartsWith(FamilyPairs.Prefix, StringComparison.Ordinal);
                if (!pair && !partitions.Contains(cell.Partition))
                    failures.Add(new(family.Id, FailureKind.CellForUnknownPartition, $"{cell.Test} holds for partition \"{cell.Partition}\", which the family does not declare"));
            }

            foreach (var exclusion in family.Info.Exclusions)
            {
                if (exclusion.Scenario is Scenario.Baseline or Scenario.ThreeSeats)
                    failures.Add(new(family.Id, FailureKind.ExclusionNotAllowed, $"{exclusion.Scenario} is required of every family"));
                if (NotARule().IsMatch(exclusion.Reason))
                    failures.Add(new(family.Id, FailureKind.ExclusionCitesItem, $"{exclusion.Scenario} is excluded for something that is no rule: \"{exclusion.Reason}\""));
                else if (!RuleStart().IsMatch(exclusion.Reason))
                    failures.Add(new(family.Id, FailureKind.ExclusionWithoutRule, $"{exclusion.Scenario} is excluded without a rule: \"{exclusion.Reason}\""));
                if (exclusion.Partition is { } p && !partitions.Contains(p))
                    failures.Add(new(family.Id, FailureKind.CellForUnknownPartition, $"the exclusion of {exclusion.Scenario} names partition \"{p}\", which the family does not declare"));
            }

            foreach (var partition in partitions)
            foreach (var scenario in Required)
            {
                var proved = own.Any(c => c.Scenario == scenario && c.Partition == partition);
                var excluded = family.Info.Exclusions.Any(e => e.Scenario == scenario && (e.Partition is null || e.Partition == partition));
                if (!proved && !excluded)
                    failures.Add(new(family.Id, FailureKind.MissingCell, $"{scenario} has no cell for partition \"{partition}\" and no exclusion by rule"));
                if (proved && excluded)
                    failures.Add(new(family.Id, FailureKind.ExcludedButProved, $"{scenario} for partition \"{partition}\" has a test and is also excluded"));
            }

            // 7.2 — each opponent wording has a three-seat cell; a node that names no player has one cell for that.
            var seatCells = own.Where(c => c.Scenario == Scenario.ThreeSeats).ToList();
            foreach (var wording in family.Info.Wordings.Where(w => !seatCells.Any(c => c.Wording == w)))
                failures.Add(new(family.Id, FailureKind.ThreeSeatsWordingMissing, $"no three-seat cell proves the wording \"{wording}\""));
            foreach (var cell in seatCells.Where(c => c.Wording is not null && !family.Info.Wordings.Contains(c.Wording)))
                failures.Add(new(family.Id, FailureKind.ThreeSeatsWordingNotDeclared, $"{cell.Test} proves the wording \"{cell.Wording}\", which FamilyInfo does not list"));
        }

        return failures;
    }

    /// <summary>The part of guard 2 that plays nothing (the catalog asks it, L8): every distinct reading the pool prints is among the
    /// <c>Baseline</c> cases and belongs to a declared partition. A family proved in the scenarios has every one of its readings.</summary>
    public static IReadOnlyList<AuditFailure> Planned(AuditedFamily family) => Planned(family, null);

    private static IReadOnlyList<AuditFailure> Planned(AuditedFamily family, IReadOnlySet<object>? readings)
    {
        var failures = new List<AuditFailure>();
        if (family.Info.Form != ProofForm.Scenarios || !family.HasMatchingProof) return failures;
        var proof = family.Proof!;
        var cases = proof.Cases.ToHashSet();
        foreach (var reading in readings ?? proof.PoolReadings.Union(proof.PrintedReadings))
        {
            if (!cases.Contains(reading))
                failures.Add(new(family.Id, FailureKind.ReadingNotPlayed, $"the pool prints {reading}, which no Baseline case plays"));
            if (!family.Info.PartitionsOrDefault.Contains(proof.PartitionOf(reading)))
                failures.Add(new(family.Id, FailureKind.ReadingWithoutPartition, $"{reading} belongs to no declared partition"));
        }
        return failures;
    }

    // ── Guard 2: EveryReading_IsPlayed ────────────────────────────────────

    internal static Task<IReadOnlyList<AuditFailure>> RegisteredReadings(string familyId,
        IReadOnlySet<object>? readings = null) =>
        CheckReadings([Registered(familyId)], FamilyRegistry.Cells, readings);

    /// <summary>A distinct reading in the pool with no <c>Baseline</c> case, or one that does not pass;
    /// a reading with no partition; a dependent family with no pair proof (set and not set). For fixture families.</summary>
    public static Task<IReadOnlyList<AuditFailure>> Readings(IReadOnlyList<AuditedFamily> families, IReadOnlyList<ProofCell> cells)
    {
        RequireFixtures(families);
        return CheckReadings(families, cells);
    }

    private static async Task<IReadOnlyList<AuditFailure>> CheckReadings(
        IReadOnlyList<AuditedFamily> families, IReadOnlyList<ProofCell> cells, IReadOnlySet<object>? readings = null)
    {
        var failures = new List<AuditFailure>();
        foreach (var family in Played(families))
        {
            var proof = family.Proof!;
            failures.AddRange(Planned(family, readings));

            foreach (var reading in proof.Cases.Where(reading => readings is null || readings.Contains(reading)))
            {
                try
                {
                    await proof.Baseline(reading);
                }
                catch (Exception e)
                {
                    failures.Add(new(family.Id, FailureKind.ReadingFailsItsCheck, $"{reading}: {e.Message.ReplaceLineEndings(" ")}"));
                }
            }

            foreach (var other in family.Info.ReadsStateOf)
            foreach (var partition in new[] { FamilyPairs.Set(other), FamilyPairs.Unset(other) })
            {
                if (!cells.Any(c => c.Family == family.Id && c.Scenario == Scenario.Baseline && c.Partition == partition))
                    failures.Add(new(family.Id, FailureKind.MissingPairProof, $"reads the state {other} sets and has no pair cell \"{partition}\""));
            }
        }

        return failures;
    }

    // ── Guard 3: EveryProof_FailsWhenItsReadingIsMutated ─────────────────

    /// <summary>A mutated fixture node that still passes the baseline; a field no fixture mutation changes (4.10).
    /// The shared mutation lanes audit registered families.</summary>
    public static async Task<IReadOnlyList<AuditFailure>> Mutations(IReadOnlyList<AuditedFamily> families)
    {
        RequireFixtures(families);
        var failures = new List<AuditFailure>();
        foreach (var family in Played(families))
        {
            failures.AddRange(await Survivors(family, family.Proof!.Cases));
            failures.AddRange(UnmutatedFields(family));
        }

        return failures;
    }

    /// <summary>A mutant of one of <paramref name="readings"/> that still passes the check of the reading it was made from: what the
    /// guard tests play, a share of a family's readings in each case (<see cref="Chunks"/>).</summary>
    public static async Task<IReadOnlyList<AuditFailure>> Survivors(AuditedFamily family, IEnumerable<object> readings)
    {
        var failures = new List<AuditFailure>();
        var proof = family.Proof!;
        foreach (var reading in readings)
        foreach (var mutant in proof.Mutations(reading))
            if (!await proof.Kills(reading, mutant))
                failures.Add(new(family.Id, FailureKind.MutantSurvives, Equals(mutant, reading)
                    ? $"Mutation left the reading unchanged: {reading}"
                    : $"{mutant} passes the check of {reading}"));
        return failures;
    }

    /// <summary>A field of the record that no mutation of any reading changes (4.10). The mutants are made and none is played.</summary>
    public static IReadOnlyList<AuditFailure> UnmutatedFields(AuditedFamily family)
    {
        var proof = family.Proof!;
        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reading in proof.Cases)
        foreach (var mutant in proof.Mutations(reading))
            foreach (var field in proof.Fields.Where(f => !Equals(f.GetValue(reading), f.GetValue(mutant))))
                changed.Add(field.Name);

        return [.. proof.Fields.Where(f => !changed.Contains(f.Name))
            .Select(f => new AuditFailure(family.Id, FailureKind.FieldNotMutated, $"no mutation changes {proof.NodeType.Name}.{f.Name}"))];
    }

    /// <summary>The mutants a case of the mutation audit plays at most: a family's readings are cut, in order, into cases of about this
    /// many mutants (a case is a family of fewer, and at least one reading), so that no case is the longest chain of a run (#5564).</summary>
    public const int MutantsPerCase = 300;

    /// <summary>A family's readings in the cases of its mutation audit: every reading of <see cref="INodeProof{TNode}.Cases"/> is in exactly one.</summary>
    public static IReadOnlyList<IReadOnlyList<object>> Chunks(AuditedFamily family, int mutantsPerCase = MutantsPerCase)
    {
        var proof = family.Proof!;
        var chunks = new List<IReadOnlyList<object>>();
        var current = new List<object>();
        var mutants = 0;
        foreach (var reading in proof.Cases)
        {
            current.Add(reading);
            mutants += proof.Mutations(reading).Count;
            if (mutants < mutantsPerCase) continue;
            chunks.Add(current);
            current = [];
            mutants = 0;
        }

        if (current.Count > 0 || chunks.Count == 0) chunks.Add(current);
        return chunks;
    }

    internal static Task<IReadOnlyList<AuditFailure>> RegisteredLineRemovals(string familyId) =>
        CheckLineRemovals([Registered(familyId)]);

    /// <summary>Exercise one real removal per partition of a fixture family.</summary>
    public static Task<IReadOnlyList<AuditFailure>> LineRemovals(IReadOnlyList<AuditedFamily> families)
    {
        RequireFixtures(families);
        return CheckLineRemovals(families);
    }

    private static async Task<IReadOnlyList<AuditFailure>> CheckLineRemovals(IReadOnlyList<AuditedFamily> families)
    {
        var failures = new List<AuditFailure>();
        foreach (var family in LineRemovable(families))
        {
            var proof = family.Proof!;
            foreach (var partition in proof.Cases.GroupBy(proof.PartitionOf))
            {
                var reading = partition.First();
                if (!await proof.KillsLineRemoval(reading))
                    failures.Add(new(family.Id, FailureKind.RemovedLineSurvives,
                        $"baseline partition '{partition.Key}' still passes without the line for {reading}"));
            }
        }
        return failures;
    }

    private static AuditedFamily Registered(string id) => FamilyRegistry.Audited.Single(family => family.Id == id);

    private static void RequireFixtures(IReadOnlyList<AuditedFamily> families)
    {
        foreach (var family in families)
            if (FamilyRegistry.Audited.Contains(family))
                throw new InvalidOperationException(
                    $"The shared guards already audit {family.Id}. Use a changed family or proof to test the audit itself.");
    }

    internal static async Task<bool> AssertionFails(Func<Task> play)
    {
        try
        {
            await play();
            return false;
        }
        catch (Xunit.Sdk.XunitException)
        {
            return true;
        }
    }

    internal static void RemoveKeyword(TestGame game, Permanent subject, string keyword)
    {
        if (!subject.HasEffectiveKeyword(keyword))
            throw new InvalidOperationException($"{subject.Name}: the mutation requires {keyword} before removal.");
        // The copy layer can still supply a copy's keyword after its attached marker is removed.
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(subject, keyword));
        if (subject.HasEffectiveKeyword(keyword))
            throw new InvalidOperationException($"{subject.Name}: {keyword} is still effective after removal.");
    }

    // ── The output ───────────────────────────────────────────────────────

    /// <summary>Every family's cells and exclusions, one line each: what the reviewer checks against the rules text.</summary>
    public static IReadOnlyList<string> Report(IReadOnlyList<AuditedFamily> families, IReadOnlyList<ProofCell> cells)
    {
        var lines = new List<string>();
        foreach (var family in families.OrderBy(f => f.Id, StringComparer.Ordinal))
        {
            if (family.Info.Form == ProofForm.PerCardGames)
            {
                lines.Add($"{family.Id}: whole-line family on per-card games (not yet in the six scenarios)");
            }
            else
            {
                lines.Add($"{family.Id}: {string.Join(", ", family.Info.Rules)}; partitions [{string.Join(", ", family.Info.PartitionsOrDefault.Select(p => $"\"{p}\""))}]");
            }
            foreach (var cell in cells.Where(c => c.Family == family.Id).OrderBy(c => c.Scenario).ThenBy(c => c.Partition, StringComparer.Ordinal))
                lines.Add($"  cell {cell.Scenario} \"{cell.Partition}\"{(cell.Wording is null ? "" : $" wording \"{cell.Wording}\"")}: {cell.Test}");
            foreach (var exclusion in family.Info.Exclusions)
                lines.Add($"  exclusion {exclusion.Scenario}{(exclusion.Partition is null ? "" : $" \"{exclusion.Partition}\"")}: {exclusion.Reason}");
        }

        return lines;
    }
}

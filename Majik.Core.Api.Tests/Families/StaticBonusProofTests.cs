using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The cells of <see cref="StaticBonusFamily"/> (#5940): the baseline plays every reading the pool prints, and
/// <c>ControlChange</c>, <c>ThreeSeats</c> and <c>Copy</c> are sweeps of the per-card game
/// (<see cref="StaticBonusLinesInAGameTests"/>) for each partition. <c>LastKnownInformation</c> is the cases of
/// <see cref="StaticBonusScenarioTests"/>. The replacement scenario is excluded by the family: a static change of power,
/// toughness or abilities is not an event (CR 611.3a, 614.1).
/// </summary>
[Trait("Category", "Guard")]
public sealed class StaticBonusProofTests(ITestOutputHelper output)
{
    internal const string F = "line.static-bonus";
    internal const string Pt = StaticBonusFamily.AttachedPt;
    internal const string Lowers = StaticBonusFamily.AttachedLowersToughness;
    internal const string Keywords = StaticBonusFamily.AttachedKeywords;
    internal const string Both = StaticBonusFamily.AttachedPtKeywords;

    private static StaticBonusProof Proof() => new();

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in ProofRunner.For(Proof()).Cases.Cast<LineReading>()) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(F, Scenario.Baseline, Partition = Pt)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Lowers)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Keywords)]
    [ProvesFamily(F, Scenario.Baseline, Partition = Both)]
    public async Task Baseline_EveryReadingChangesTheCreatureItIsOnExactly(string parameters) =>
        await ProofRunner.For(Proof()).Baseline(new LineReading("static-bonus", parameters));

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Pt)]
    public Task ControlChange_EveryCardOfAChange() =>
        Proof().Sweep(Pt, Variant.ControlChange, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Lowers)]
    public Task ControlChange_EveryCardThatLowersToughness() =>
        Proof().Sweep(Lowers, Variant.ControlChange, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Keywords)]
    public Task ControlChange_EveryCardOfKeywords() =>
        Proof().Sweep(Keywords, Variant.ControlChange, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ControlChange, Partition = Both)]
    public Task ControlChange_EveryCardOfAChangeAndKeywords() =>
        Proof().Sweep(Both, Variant.ControlChange, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Pt)]
    public Task ThreeSeats_EveryCardOfAChange() =>
        Proof().Sweep(Pt, Variant.ThreeSeats, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Lowers)]
    public Task ThreeSeats_EveryCardThatLowersToughness() =>
        Proof().Sweep(Lowers, Variant.ThreeSeats, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Keywords)]
    public Task ThreeSeats_EveryCardOfKeywords() =>
        Proof().Sweep(Keywords, Variant.ThreeSeats, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.ThreeSeats, Partition = Both)]
    public Task ThreeSeats_EveryCardOfAChangeAndKeywords() =>
        Proof().Sweep(Both, Variant.ThreeSeats, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Pt)]
    public Task Copy_EveryCardOfAChange() =>
        Proof().Sweep(Pt, Variant.Copy, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Lowers)]
    public Task Copy_EveryCardThatLowersToughness() =>
        Proof().Sweep(Lowers, Variant.Copy, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Keywords)]
    public Task Copy_EveryCardOfKeywords() =>
        Proof().Sweep(Keywords, Variant.Copy, StaticBonusLinesInAGameTests.Play, output);

    [Fact]
    [ProvesFamily(F, Scenario.Copy, Partition = Both)]
    public Task Copy_EveryCardOfAChangeAndKeywords() =>
        Proof().Sweep(Both, Variant.Copy, StaticBonusLinesInAGameTests.Play, output);

    // ── The whole family through the three guards ───────────────────────

    /// <summary>Every reading plays, every mutant of each is killed and every cell is there; the run time is
    /// printed and held only when benchmarks are on (#5136, #5564).</summary>
    [Fact]
    public void TheFamily_PassesTheThreeFamilyGuards()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == F);
        var cells = FamilyRegistry.Cells.Where(c => c.Family == F).ToList();
        var mutants = family.Proof!.Cases.Sum(r => family.Proof.Mutations(r).Count);
        List<AuditFailure> failures = [];

        Benchmark.Within(TimeSpan.FromSeconds(60), () => failures = Task.Run(async () => FamilyAudit
                .Cells([family], cells, FamilyRegistry.IsRealGame)
                .Concat(await FamilyAudit.Readings([family], cells))
                .Concat(await FamilyAudit.Mutations([family]))
                .ToList()).GetAwaiter().GetResult(),
            elapsed => output.WriteLine($"audit of {F}: {family.Proof.Cases.Count} readings, {mutants} mutants, "
                + $"{elapsed.TotalMilliseconds:F0} ms"));

        failures.Should().BeEmpty();
    }

    /// <summary>The proof builds the card from the family's definition and compares it with exactly what the line prints.</summary>
    private sealed class Padded(Func<LineReading, IEnumerable<AbilityDef>> abilities) : StaticBonusProof
    {
        protected override IEnumerable<AbilityDef> Abilities(LineReading node) => abilities(node);
    }

    private static IEnumerable<AbilityDef> Printed(LineReading node) => new StaticBonusFamily().Define(node)!;

    /// <summary>The same reading with one more keyword the line does not print.</summary>
    private static LineReading WithAnotherKeyword(LineReading node)
    {
        var parts = StaticBonusFamily.Parse(node.Parameters)!;
        var extra = parts.Keywords.Contains("Flying", StringComparer.OrdinalIgnoreCase) ? "reach" : "flying";
        return node with { Parameters = parts.Keywords.IsEmpty ? $"{node.Parameters} {extra}" : $"{node.Parameters}|{extra}" };
    }

    private static object[] Extra(string name, Func<LineReading, IEnumerable<AbilityDef>> abilities) => [name, abilities];

    public static IEnumerable<object[]> ExtraAbilities() =>
    [
        Extra("a second static change", node => Printed(node).Append(
            new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo, new LayerPart.PtModify(PtFormula.Of(1, 0)))))),
        Extra("a keyword the card has itself", node => Printed(node).Append(new AbilityDef.Keyword("Flying"))),
        Extra("a keyword more in the part", node => new StaticBonusFamily().Define(WithAnotherKeyword(node))!),
        Extra("a static ability that gives a keyword to the creature", node => Printed(node).Append(
            new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo, new LayerPart.Abilities(AbilityChange.AddKeywords("Flying")))))),
    ];

    /// <summary>
    /// Three reviews of family proofs found an unprinted extra ability on the built card that survived every game test.
    /// This proof compares the built card with exactly the printed line, so each extra ability fails the baseline of every
    /// reading, whichever partition it is in.
    /// </summary>
    [Theory]
    [MemberData(nameof(ExtraAbilities))]
    public async Task TheBaseline_RejectsAnAbilityTheLineDoesNotPrint_ForEveryReading(
        string extra, Func<LineReading, IEnumerable<AbilityDef>> abilities)
    {
        var proof = new Padded(abilities);
        var runner = ProofRunner.For(proof);
        var readings = ProofRunner.For(Proof()).Cases.Cast<LineReading>().ToList();
        readings.Should().NotBeEmpty();
        foreach (var reading in readings)
            await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(() => runner.Baseline(reading));
        output.WriteLine($"{extra}: rejected for each of {readings.Count} readings");
    }
}

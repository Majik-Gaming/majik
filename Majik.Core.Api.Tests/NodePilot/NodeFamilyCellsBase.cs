using Majik.Core.Api.Tests.Families;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.NodePilot;

/// <summary>
/// The cells of a node family in the scenarios it needs (spec 4.7), declared once for every family whose proof is a
/// <see cref="TreeProof{TNode}"/>: a family's file is <c>public sealed class ManaCostCells : NodeFamilyCells&lt;ManaCostProof&gt;;</c>.
/// Each cell plays every frame that holds one of the family's readings in the real activated frame (<see cref="NodeCells"/>);
/// the games are the same ones the family's own copy of the cell played. <see cref="FamilyRegistry.Cells"/> reads the family from
/// the proof, and one cell for each partition of its <see cref="Majik.Core.CardText.FamilyInfo"/> from <see cref="ProvesScenarioAttribute"/>.
/// A family that excludes a scenario by rule derives from the class that does not have its cell; one whose cell differs overrides the
/// <c>Play</c> member of it. xUnit runs the inherited methods once for each subclass.
/// </summary>
[ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
[Trait("NotAGuard", "plays the generated games of a family; the family guards check the family")]
public abstract class NodeFamilyCells<TProof> where TProof : ITreeProof, new()
{
    protected static readonly TProof Proof = new();

    /// <summary>What the last-known-information cell plays: the source leaves, and the targets leave. A family none of whose frames has a
    /// target plays the second as nothing.</summary>
    protected virtual Variant[] Leaving => [Variant.SourceLeaves, Variant.TargetLeaves];

    [Fact]
    [ProvesScenario(Scenario.Baseline)]
    public Task Baseline() => NodeCells.Baseline(Proof);

    [Fact]
    [ProvesScenario(Scenario.ControlChange)]
    public Task ControlChange() => NodeCells.Under(Proof, Variant.ControlChange);

    [Fact]
    [ProvesScenario(Scenario.LastKnownInformation)]
    public async Task LastKnownInformation()
    {
        foreach (var variant in Leaving) await NodeCells.Under(Proof, variant);
    }

    [Fact]
    [ProvesScenario(Scenario.ThreeSeats)]
    public Task ThreeSeats() => NodeCells.Under(Proof, Variant.ThreeSeats);

    [Fact]
    [ProvesScenario(Scenario.Copy)]
    public Task Copy() => PlayCopy();

    /// <summary>Every reading through a real copy of the definition-built permanent (CR 707.2).</summary>
    protected virtual Task PlayCopy() => NodeCells.Under(Proof, Variant.Copy);
}

/// <summary>
/// <see cref="NodeFamilyCells{TProof}"/> with the replacement cell, for a family whose <see cref="Majik.Core.CardText.FamilyInfo"/> does not
/// exclude <see cref="Scenario.Replacement"/> by rule.
/// </summary>
public abstract class NodeFamilyCellsWithReplacement<TProof> : NodeFamilyCells<TProof> where TProof : ITreeProof, new()
{
    [Fact]
    [ProvesScenario(Scenario.Replacement)]
    public Task Replacement() => PlayReplacement();

    /// <summary>The replacement effect the family's frames meet: a card that would go to the graveyard is exiled, a symbol's life is paid twice.</summary>
    protected virtual Task PlayReplacement() => NodeCells.Under(Proof, Variant.Replaced);
}

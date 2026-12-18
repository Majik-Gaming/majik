using Majik.Core.CardText;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Marks a real-game test as one cell of a node family's or frame's proof
/// (line-shape proof design 4.6): the family, the scenario, the partition it holds for
/// and, for <see cref="Scenario.ThreeSeats"/>, the opponent wording it covers (7.2).
/// <c>FamilyProofGuardTests</c> holds every proved family to a cell, or an exclusion
/// by rule, for each partition and scenario. The older proof attributes folded into it in step L10.
/// </summary>
/// <remarks>A dependent family's pair proof (4.9) is a <see cref="Scenario.Baseline"/> cell whose
/// partition is <see cref="FamilyPairs.Set"/> or <see cref="FamilyPairs.Unset"/> of the family it reads.</remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class ProvesFamilyAttribute(string family, Scenario scenario) : Attribute
{
    public string Family { get; } = family;
    public Scenario Scenario { get; } = scenario;

    /// <summary>The partition the cell holds for; empty for a family with one.</summary>
    public string Partition { get; init; } = "";

    /// <summary>The opponent wording a three-seat cell covers; null for a node that names no player.</summary>
    public string? Wording { get; init; }
}

/// <summary>
/// Marks a cell of <see cref="Majik.Core.Api.Tests.NodePilot.NodeFamilyCells{TProof}"/> that holds for whichever family a concrete subclass
/// proves: <see cref="FamilyRegistry"/> reads the family from the subclass's proof and the partitions from its <see cref="Majik.Core.CardText.FamilyInfo"/>,
/// so a family declares its six cells once, in the base, and not in a copy of them.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ProvesScenarioAttribute(Scenario scenario) : Attribute
{
    public Scenario Scenario { get; } = scenario;
}

/// <summary>
/// The partitions a subclass of <see cref="Majik.Core.Api.Tests.NodePilot.NodeFamilyCells{TProof}"/> proves, when it is not all of the family's
/// (the rest have cells of their own, written as <see cref="ProvesFamilyAttribute"/> tests).
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ProvesPartitionsAttribute(params string[] partitions) : Attribute
{
    public IReadOnlyList<string> Partitions { get; } = partitions;
}

/// <summary>The partition names of a pair proof (4.9): the state another family's line sets, set and not set.</summary>
public static class FamilyPairs
{
    public const string Prefix = "pair:";

    public static string Set(string family) => $"{Prefix}{family}:set";

    public static string Unset(string family) => $"{Prefix}{family}:unset";
}

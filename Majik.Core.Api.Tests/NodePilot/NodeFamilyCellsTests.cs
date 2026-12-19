using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.NodePilot;

/// <summary>
/// #5564 — a family declares its six cells once, in <see cref="NodeFamilyCells{TProof}"/>. The audit sees them as it sees a cell written
/// out by hand: a family whose subclass leaves one out, or has one the family excludes by rule, fails.
/// </summary>
[Trait("Category", "Guard")]
public sealed class NodeFamilyCellsTests
{
    private static readonly Scenario[] AllScenarios = Enum.GetValues<Scenario>();

    private static AuditedFamily Family(string id) => FamilyRegistry.Audited.Single(f => f.Id == id);

    private static IReadOnlyList<AuditFailure> Audit(string family, Type cells) =>
        FamilyAudit.Cells([Family(family)], [.. FamilyRegistry.CellsOf(cells, FamilyRegistry.Families)], FamilyRegistry.IsRealGame);

    [Fact]
    public void ASubclassOfTheBase_ProvesAllSixScenarios_InRealGames()
    {
        var cells = FamilyRegistry.CellsOf(typeof(ManaCostFixtureCells), FamilyRegistry.Families).ToList();

        cells.Select(c => c.Scenario).Should().BeEquivalentTo(AllScenarios);
        cells.Should().OnlyContain(c => c.Family == "cost.mana" && c.Test.StartsWith(nameof(ManaCostFixtureCells) + ".", StringComparison.Ordinal));
        Audit("cost.mana", typeof(ManaCostFixtureCells)).Should().BeEmpty();
    }

    [Fact]
    public void ASubclassWithoutTheReplacementCell_FailsAFamilyThatDoesNotExcludeIt() =>
        Audit("cost.mana", typeof(ManaCostWithoutReplacementFixtureCells)).Should().ContainSingle().Which.Should().Match<AuditFailure>(
            f => f.Kind == FailureKind.MissingCell && f.Message.StartsWith(nameof(Scenario.Replacement), StringComparison.Ordinal));

    [Fact]
    public void ASubclassWithTheReplacementCell_FailsAFamilyThatExcludesItByRule() =>
        Audit("cost.tap", typeof(TapCostWithReplacementFixtureCells)).Should().ContainSingle().Which.Kind.Should().Be(FailureKind.ExcludedButProved);

    [Fact]
    public void EveryCellOfTheBases_IsAFact_AndHasAScenario()
    {
        foreach (var type in new[] { typeof(NodeFamilyCells<>), typeof(NodeFamilyCellsWithReplacement<>) })
        {
            var methods = type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.DeclaredOnly).Where(m => m.GetCustomAttributes(typeof(FactAttribute), false).Length > 0);
            methods.Should().OnlyContain(m => m.GetCustomAttributes(typeof(ProvesScenarioAttribute), false).Length == 1, type.Name);
        }

        FamilyRegistry.Cells.Where(c => c.Test.EndsWith("Cells.Replacement", StringComparison.Ordinal)).Select(c => c.Family)
            .Should().OnlyContain(f => Family(f).Info.Exclusions.All(e => e.Scenario != Scenario.Replacement));
    }
}

// Fixtures: abstract, so that xUnit plays none of them and the registry finds none (it reads concrete classes). Top level, as the
// audit looks a cell's class up by name.

public abstract class ManaCostFixtureCells : NodeFamilyCellsWithReplacement<ManaCostProof>;

public abstract class ManaCostWithoutReplacementFixtureCells : NodeFamilyCells<ManaCostProof>;

public abstract class TapCostWithReplacementFixtureCells : NodeFamilyCellsWithReplacement<TapCostProof>;

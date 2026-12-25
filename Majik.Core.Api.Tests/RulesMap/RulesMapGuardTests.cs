using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.RulesMap;

/// <summary>
/// #5370 — build the map from source citations and check the hand-kept inputs.
/// CI and <c>tools/rules-map.sh</c> request the map and its changes as evidence.
/// </summary>
[Trait("Category", "Guard")]
public sealed class RulesMapGuardTests
{
    private static readonly Lazy<RulesMap.Inventory> Inventory = new(() => RulesMap.Scan());
    private static IReadOnlyList<string> RuleNumbers => RulesMap.ReadRuleNumbers(Ratchet.Working);
    private static IReadOnlyList<RulesMap.OwnerRow> Owners => RulesMap.ReadOwners(Ratchet.Working);

    [Fact]
    public void TheMap_IsBuilt_AndItsChangesAreWritten()
    {
        var list = RuleNumbers;
        var rows = RulesMap.Build(list, Owners, Inventory.Value);
        var inventoryFile = Environment.GetEnvironmentVariable(RulesMap.InventoryVariable);
        if (!string.IsNullOrEmpty(inventoryFile))
            File.WriteAllText(inventoryFile, RulesMap.Describe(list, Inventory.Value));

        var evidence = Environment.GetEnvironmentVariable(RulesMap.EvidenceVariable);
        if (string.IsNullOrEmpty(evidence)) return;
        var changes = RulesMap.FormatChanges(Ratchet.Base, rows);
        Directory.CreateDirectory(evidence);
        File.WriteAllText(Path.Combine(evidence, "rules-map.tsv"), RulesMap.Format(rows));
        File.WriteAllText(Path.Combine(evidence, "changes.tsv"), changes);
    }

    [Fact]
    public void EveryCitation_NamesARuleOfThisEdition() =>
        RulesMap.CitationProblems(RuleNumbers, Inventory.Value).Should().BeEmpty();

    [Fact]
    public void DocumentationAndData_CiteExistingRules() =>
        RulesMap.OtherCitationProblems(RuleNumbers, Ratchet.Working).Should().BeEmpty();

    [Fact]
    public void TheOwnersFile_NamesOnlyRulesOfTheList()
    {
        var owners = Owners;
        owners.Should().NotBeEmpty();
        RulesMap.OwnerProblems(owners, RuleNumbers).Should().BeEmpty();
    }

    [Fact]
    public void TheRuleList_HasEveryRuleOnceInOrder()
    {
        var list = RuleNumbers;
        list.Should().OnlyHaveUniqueItems().And.OnlyContain(n => System.Text.RegularExpressions.Regex.IsMatch(n, @"^[1-9]\d\d\.\d+[a-z]{0,2}$"));
        list.Should().Contain(["704.5j", "704.5aa", "613.8", "702.9a", "713.1", "723.3c", "734.1"]);
    }

    [Fact]
    public void TheTable_HasOneRowForEachRule_AndNamesAnOwnerOnlyForAGap()
    {
        var list = RuleNumbers;
        var rows = RulesMap.Format(RulesMap.Build(list, Owners, Inventory.Value))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(l => l.Split('\t')).ToList();
        rows.Select(r => r[0]).Should().Equal(list);
        rows.Should().OnlyContain(r => r.Length == 4);
        rows.Where(r => r[1] == RulesMap.Proved).Should().OnlyContain(r => r[3] == "");
    }
}

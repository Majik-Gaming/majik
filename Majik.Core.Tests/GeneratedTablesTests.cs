using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests;

/// <summary>#5085 — what a guard of a generated table tells its reader, and the
/// end state each table names.</summary>
[Trait("Category", "Guard")]
public class GeneratedTablesTests
{
    [Fact]
    public void TheFailureMessage_NamesTheExactCommand() =>
        GeneratedTables.HowToRegenerate("zones").Should().Contain(
            "MAJIK_UPDATE_ZONE_FUNNEL_SITES=1 tools/test-slot.sh -- dotnet test Majik.Core.Tests " +
            "--filter \"FullyQualifiedName~ZoneFunnelScanTests.NoNewSiteGoesAroundTheZoneFunnel\"")
            .And.Contain("tools/lower-ratchets.sh");

    [Fact]
    public void ExactOverloadLossesAndFactoryAllowances_HaveSeparateCommands()
    {
        GeneratedTables.HowToRegenerate("overloads").Should().Contain(
            "FullyQualifiedName~UncalledOverloadGuardTests.NoCardGetsLessFromADeckThanFromItsFactory")
            .And.Contain("tools/pr-refresh.sh --regenerate");
        GeneratedTables.HowToRegenerate("overload-factories").Should().Contain(
            "FullyQualifiedName~UncalledOverloadGuardTests.NoFactoryGainsAParameterNoGamePasses")
            .And.Contain("tools/lower-ratchets.sh");
    }

    [Fact]
    public void EveryRegisteredTable_NamesWhatEndsIt()
    {
        var problems = GeneratedTables.EndStateProblems(Ratchet.Rows(Ratchet.Working.Read(GeneratedTables.List)));
        problems.Should().BeEmpty(
            "every row of scripts/generated-tables.tsv has an end state: permanent, zero by #N, deleted with #N, " +
            "or undecided (see the header of that file and docs/reference/generated-tables.md)");
    }

    [Fact]
    public void ANewTable_CannotBeUndecided() =>
        Ratchet.Rises("undecided-end-state", tree => GeneratedTables.UndecidedByName(Ratchet.Rows(tree.Read(GeneratedTables.List))))
            .Should().BeEmpty("only the tables that had no end state when the column was added may say undecided: name the item that ends yours");

    [Theory]
    [InlineData("permanent", true)]
    [InlineData("undecided", true)]
    [InlineData("zero by #5274", true)]
    [InlineData("zero by #4479,#5019", true)]
    [InlineData("deleted with #4631", true)]
    [InlineData("zero by", false)]
    [InlineData("zero by 5274", false)]
    [InlineData("deleted with the factories", false)]
    [InlineData("permanent #5274", false)]
    [InlineData("", false)]
    public void TheVocabulary_IsFixed(string end, bool valid)
    {
        string[] row = ["t", "a/b.tsv", "1", "-", "-", "-", "-", "-", "-", "2", end];
        GeneratedTables.EndStateProblems([row]).Should().HaveCount(valid ? 0 : 1);
    }

    [Fact]
    public void ARowWithNoEndColumn_IsReported_AndCountsAsUndecided()
    {
        string[] old = ["t", "a/b.tsv", "1", "-", "-", "-", "-", "-", "-", "2"];
        GeneratedTables.EndStateProblems([old]).Should().ContainSingle().Which.Should().Contain("no end state");
        GeneratedTables.UndecidedByName([old, old]).Should().Equal(new Dictionary<string, int> { ["t"] = 2 });
    }
}

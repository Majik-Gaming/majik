using FluentAssertions;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5564 — the mutant counts of <see cref="MutantCounts"/>: every family the mutation audit plays has a row, and no row is above the
/// count the family generates now. These tests generate the mutants and play none; the cases of <see cref="FamilyMutationLanes"/> play them.
/// </summary>
[Trait("Category", "Guard")]
public sealed class FamilyMutantCountTests
{
    private static IReadOnlyDictionary<string, int> Current(IEnumerable<AuditedFamily> families) =>
        FamilyAudit.Played(families).ToDictionary(f => f.Id, MutantCounts.Of, StringComparer.Ordinal);

    /// <summary>The checks of a family's mutation audit that play no game: a family generates at least the mutants its row records, and a
    /// field of its node that no mutant changes fails (design 4.10). Each family is a case, so a family fails under its own name.</summary>
    [Theory]
    [MemberData(nameof(FamilyProofGuardTests.PlayedFamilies), MemberType = typeof(FamilyProofGuardTests))]
    public void EveryFamily_GeneratesAtLeastTheMutantsItDid_AndMutatesEveryField(string family)
    {
        var audited = FamilyRegistry.Audited.Single(f => f.Id == family);

        MutantCounts.Of(audited).Should().BeGreaterThanOrEqualTo(MutantCounts.Recorded().GetValueOrDefault(family),
            $"{family} generates fewer mutants than its row records: a mutant that is no longer played proves nothing");
        FamilyAudit.UnmutatedFields(audited).Should().BeEmpty();
    }

    [Fact]
    public void TheTable_IsCurrent_AndNoFamilyPlaysFewerMutantsThanItDid()
    {
        var current = Current(FamilyRegistry.Audited);
        var recorded = MutantCounts.Recorded();

        MutantCounts.Falls(current, recorded, FamilyRegistry.Audited.Select(f => f.Id).ToHashSet(StringComparer.Ordinal)).Should().BeEmpty(
            "a family's mutant count may rise and never fall: a mutant that is no longer played proves nothing (#5564). " +
            "A fall that is right is an edit of the row, with the reason in the pull request");

        if (Environment.GetEnvironmentVariable(MutantCounts.Switch) == "1")
            MutantCounts.Write(current);

        var written = MutantCounts.Recorded();
        written.Keys.Order(StringComparer.Ordinal).Should().Equal(current.Keys.Order(StringComparer.Ordinal),
            $"every family the mutation audit plays has a row; regenerate with `{MutantCounts.Command}` and review the diff");
        written.Should().Equal(current, $"the table records what the families generate; regenerate with `{MutantCounts.Command}`");
    }

    [Fact]
    public void ACountBelowTheRecord_IsAFall()
    {
        var recorded = new Dictionary<string, int> { ["a"] = 5, ["b"] = 3 };

        var both = new HashSet<string> { "a", "b" };

        MutantCounts.Falls(new Dictionary<string, int> { ["a"] = 4, ["b"] = 3 }, recorded, both).Should().Equal(["a: 4 mutants, 5 recorded"]);
        MutantCounts.Falls(new Dictionary<string, int> { ["a"] = 6, ["b"] = 3 }, recorded, both).Should().BeEmpty("a rise is not a fall");
        MutantCounts.Falls(new Dictionary<string, int> { ["b"] = 3 }, recorded, both).Should().Equal(
            ["a: 0 mutants, 5 recorded"], "a family still registered that the audit no longer plays is a fall");
        MutantCounts.Falls(new Dictionary<string, int> { ["b"] = 3 }, recorded, new HashSet<string> { "b" }).Should().BeEmpty(
            "a family that is gone is the table's to drop");
    }

    [Fact]
    public void TheTable_RoundTrips()
    {
        var counts = new Dictionary<string, int> { ["z.last"] = 2, ["a.first"] = 7 };

        MutantCounts.Parse(MutantCounts.Render(counts)).Should().Equal(counts);
        MutantCounts.Render(counts).Should().Contain("a.first\t7\nz.last\t2\n");
    }
}

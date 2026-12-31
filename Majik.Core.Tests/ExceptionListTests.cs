using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests;

/// <summary>#5828 — the exception lists kept as data files
/// (<see cref="ExceptionList"/>) stay sorted with one entry per key, so
/// <c>tools/pr-refresh.sh</c> can merge them by row.</summary>
[Trait("Category", "Guard")]
public class ExceptionListTests
{
    [Fact]
    public void EveryRegisteredList_IsSorted_WithOneEntryForEachKey()
    {
        var tree = Ratchet.Working;
        var lists = ExceptionList.Registered(tree.Read(GeneratedTables.List) ?? "");
        lists.Should().NotBeEmpty($"{GeneratedTables.List} registers the exception lists");

        var problems = new List<string>();
        foreach (var list in lists)
        {
            var text = tree.Read(list.Path);
            if (text is null) problems.Add($"{list.Path}: registered exception list is missing");
            else problems.AddRange(ExceptionList.Problems(text, list.KeyColumns).Select(p => $"{list.Path}: {p}"));
        }

        problems.Should().BeEmpty("an exception list is one entry per line, sorted by its key, with no key twice");
    }

    [Theory]
    [InlineData("# head\nA\t1\nB\t2\n", 1, null)]
    [InlineData("# head\n", 1, null)]
    // Column by column: "A" sorts before "A B" whatever follows it.
    [InlineData("A\tz\nA B\ta\n", 1, null)]
    [InlineData("A\t2\tx\nA\t3\tx\n", 2, null)]
    [InlineData("B\t2\nA\t1\n", 1, "out of order")]
    [InlineData("A\t1\nA\t2\n", 1, "listed twice")]
    [InlineData("A\t1\n\nB\t2\n", 1, "comments go at the top")]
    [InlineData("A\t1\n# note\nB\t2\n", 1, "comments go at the top")]
    [InlineData("A\t1\nB\n", 1, "fields")]
    [InlineData("A\t1\nB\t\n", 1, "fields")]
    [InlineData("A\t1", 1, "does not end")]
    public void TheShape_IsChecked(string text, int keyColumns, string? problem)
    {
        var problems = ExceptionList.Problems(text, keyColumns);
        if (problem is null) problems.Should().BeEmpty();
        else problems.Should().ContainSingle().Which.Should().Contain(problem);
    }

    [Fact]
    public void AStaleEntry_LeavesTheList_AndTheRestIsUntouched()
    {
        const string text = "# A|1 stays in the comment\nA\t1\t4\nA\t10\t4\nSay \"No\"\t1\t4\n";

        ExceptionList.Without(text, r => r[0] == "A" && r[1] == "1" || r[0].StartsWith("Say", StringComparison.Ordinal))
            .Should().Be("# A|1 stays in the comment\nA\t10\t4\n");
    }

    [Fact]
    public void AnEntryOfNoList_IsRefused()
    {
        string[][] rows = [["Gate", "a"], ["Gat", "b"]];

        FluentActions.Invoking(() => ExceptionList.OfLists(rows, "Gate", "SoakOnly"))
            .Should().Throw<InvalidOperationException>().WithMessage("no list is called Gat:*");
        ExceptionList.OfLists(rows, "Gate", "Gat").Should().BeSameAs(rows);
    }

    [Fact]
    public void TheRegistry_GivesPathsAndKeyColumns() =>
        ExceptionList.Registered("# format: 1\nexceptions\ta/b.tsv\t3\t-\nzones\tc.tsv\t2\tcount\n")
            .Should().Equal(("a/b.tsv", 3));
}

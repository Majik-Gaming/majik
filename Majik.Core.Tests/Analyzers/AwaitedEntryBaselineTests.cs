using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Analyzers;

[Trait("Category", "Guard")]
public sealed class AwaitedEntryBaselineTests
{
    private const string File = "Majik.Core.Analyzers/awaited-entry-sites.tsv";

    [Fact]
    public void NewSitesCannotBeAdded()
    {
        var rows = Ratchet.Rows(Ratchet.Working.Read(File)).ToArray();
        rows.Should().OnlyContain(row => row.Length == 3
            && (row[1] == "#5517" || row[1] == "#5518" || row[1] == "#5519")
            && !string.IsNullOrWhiteSpace(row[2]));
        var previous = Ratchet.Base?.Read(File);
        if (previous is null) return; // Initial seed.
        Grown(rows, Ratchet.Rows(previous).ToArray()).Should().BeEmpty(
            "a synchronous entry is never added: fingerprints may change, the sites of an owner item in a file may not rise");
    }

    [Fact]
    public void AReFingerprintedSiteIsAllowed_AndANewOneIsNot()
    {
        string[][] onMain = [["AA.1", "#5518", "Zone move (A.cs)"]];

        // #5772: the fingerprint holds the method's parameter types, so dropping one re-keys its sites.
        Grown([["BB.1", "#5518", "Zone move (A.cs)"]], onMain).Should().BeEmpty();
        Grown([["AA.1", "#5518", "Zone move (A.cs)"], ["BB.1", "#5518", "Zone move (A.cs)"]], onMain)
            .Should().ContainSingle();
        Grown([["BB.1", "#5518", "Zone move (B.cs)"]], onMain).Should().ContainSingle();
    }

    /// <summary>The owner item and reason (which names the file) that hold more sites than on main.</summary>
    private static IEnumerable<string> Grown(IReadOnlyList<string[]> now, IReadOnlyList<string[]> onMain)
    {
        var before = onMain.CountBy(row => $"{row[1]} {row[2]}").ToDictionary(c => c.Key, c => c.Value);
        return now.CountBy(row => $"{row[1]} {row[2]}")
            .Where(c => c.Value > before.GetValueOrDefault(c.Key))
            .Select(c => c.Key);
    }
}

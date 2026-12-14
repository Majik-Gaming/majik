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
        // Exact: a row not on main needs its own growth row, which only a re-fingerprinted site earns (the
        // fingerprint holds its method's parameter types, so a signature change re-keys it).
        Ratchet.Rises("awaited-entry", tree => Ratchet.Rows(tree.Read(File)).CountBy(row => row[0]).ToDictionary())
            .Should().BeEmpty("a synchronous entry is never added");
    }
}

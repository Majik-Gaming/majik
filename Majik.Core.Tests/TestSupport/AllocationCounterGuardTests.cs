using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Majik.Core.Tests.TestSupportGuards;

[Trait("Category", "Guard")]
public sealed class AllocationCounterGuardTests
{
    private const string Table = "Majik.Core.Tests/TestSupport/legacy-allocation-counters.tsv";

    [Fact]
    public void RawCountersAreConfinedToTestSupportAndTheLegacyFiles()
    {
        var tree = Ratchet.Working;
        var listed = LegacyFiles(tree.Read(Table));
        var projects = Directory.EnumerateFiles(Ratchet.RepoRoot(), "*.csproj", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateDirectories(Ratchet.RepoRoot(), "Majik.*")
                .SelectMany(dir => Directory.EnumerateFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly)))
            .Where(project => Path.GetFileName(project).Contains(".Tests", StringComparison.Ordinal))
            .Select(project => Path.GetFileName(Path.GetDirectoryName(project))!)
            .Distinct(StringComparer.Ordinal).ToArray();
        var found = tree.Sources(projects, ".cs")
            .Where(file => UsesRawCounter(file.Text))
            .Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        var unexpected = found.Except(listed).Order(StringComparer.Ordinal);
        var obsolete = listed.Except(found).Order(StringComparer.Ordinal);

        Assert.True(found.SetEquals(listed),
            $"Use AllocationMeasurement.MinimumBytes for new measurements in: {string.Join(", ", unexpected)}. "
            + $"Remove obsolete entries from {Table}: {string.Join(", ", obsolete)}.");
    }

    [Fact]
    public void TheLegacyListOnlyShrinks()
    {
        if (Ratchet.Base?.Read(Table) is not { } baseline) return;

        var added = LegacyFiles(Ratchet.Working.Read(Table)).Except(LegacyFiles(baseline));
        Assert.Empty(added);
    }

    private static bool UsesRawCounter(string source)
    {
        if (!source.Contains("GetAllocatedBytesForCurrentThread", StringComparison.Ordinal)
            && !source.Contains("GetTotalAllocatedBytes", StringComparison.Ordinal))
            return false;

        return CSharpSyntaxTree.ParseText(source).GetRoot().DescendantTokens()
            .Any(token => token.IsKind(SyntaxKind.IdentifierToken)
                && token.ValueText is "GetAllocatedBytesForCurrentThread" or "GetTotalAllocatedBytes");
    }

    private static HashSet<string> LegacyFiles(string? table) => Ratchet.Rows(table)
        .ToDictionary(row => row[0], row => row[1], StringComparer.Ordinal)
        .Keys.ToHashSet(StringComparer.Ordinal);
}

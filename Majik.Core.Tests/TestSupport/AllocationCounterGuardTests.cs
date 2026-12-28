using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.TestSupportGuards;

[Trait("Category", "Guard")]
public sealed class AllocationCounterGuardTests
{
    private const string Table = "Majik.Core.Tests/TestSupport/legacy-allocation-counters.tsv";

    private static readonly Dictionary<string, (int Count, string Reason)> CleanBaselines = new()
    {
        ["Majik.Core.Api.Tests/Families/SupertypeReadPerformanceTests.cs"] = (1, "Types-only cost sets the combined budget."),
        ["Majik.Core.Tests/Layers/GreatestPowerQuantityTests.cs"] = (1, "One creature is the baseline for a hundred."),
        ["Majik.Core.Tests/TestSupport/AllocationMeasurementTests.cs"] = (10, "Direct tests of the measurement API and its clean-pass behavior."),
    };

    [Fact]
    public void FixedBudgetsUseAtMost()
    {
        var found = Ratchet.Working.Sources(TestProjects(), ".cs")
            .Where(file => file.Text.Contains("MinimumBytes", StringComparison.Ordinal)
                        || file.Text.Contains("MinimumWarmBytes", StringComparison.Ordinal))
            .Select(file => (file.Path, CountCleanCalls(file.Text)))
            .Where(file => file.Item2 > 0)
            .ToDictionary(file => file.Path, file => file.Item2, StringComparer.Ordinal);
        var unexpected = found.Where(file => file.Value > CleanBaselines.GetValueOrDefault(file.Key).Count)
            .Select(file => file.Key);
        var obsolete = CleanBaselines.Where(file => found.GetValueOrDefault(file.Key) < file.Value.Count)
            .Select(file => file.Key);

        Assert.True(found.Count == CleanBaselines.Count
            && found.All(file => file.Value == CleanBaselines.GetValueOrDefault(file.Key).Count),
            $"Use AllocationMeasurement.MeasureBytes(...).AtMost(limit) for fixed budgets in: {string.Join(", ", unexpected)}. "
            + $"Adjust obsolete clean baseline entries: {string.Join(", ", obsolete)}.");
    }

    [Fact]
    public void RawCountersAreConfinedToTestSupportAndTheLegacyFiles()
    {
        var tree = Ratchet.Working;
        var listed = LegacyFiles(tree.Read(Table));
        var found = tree.Sources(TestProjects(), ".cs")
            .Where(file => UsesRawCounter(file.Text))
            .Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        var unexpected = found.Except(listed).Order(StringComparer.Ordinal);
        var obsolete = listed.Except(found).Order(StringComparer.Ordinal);

        Assert.True(found.SetEquals(listed),
            $"Use AllocationMeasurement.MeasureBytes(...).AtMost(limit) for new fixed budgets in: {string.Join(", ", unexpected)}. "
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

    private static int CountCleanCalls(string source) =>
        CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Count(call => (call.Expression switch
            {
                MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
                IdentifierNameSyntax name => name.Identifier.ValueText,
                _ => "",
            }) is "MinimumBytes" or "MinimumWarmBytes");

    private static string[] TestProjects() =>
        Directory.EnumerateFiles(Ratchet.RepoRoot(), "*.csproj", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateDirectories(Ratchet.RepoRoot(), "Majik.*")
                .SelectMany(dir => Directory.EnumerateFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly)))
            .Where(project => Path.GetFileName(project).Contains(".Tests", StringComparison.Ordinal))
            .Select(project => Path.GetFileName(Path.GetDirectoryName(project))!)
            .Distinct(StringComparer.Ordinal).ToArray();

    private static HashSet<string> LegacyFiles(string? table) => Ratchet.Rows(table)
        .ToDictionary(row => row[0], row => row[1], StringComparer.Ordinal)
        .Keys.ToHashSet(StringComparer.Ordinal);
}

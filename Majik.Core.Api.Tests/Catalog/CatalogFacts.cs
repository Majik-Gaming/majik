using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardText;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>Each family's standing, cells, exclusions and blocks. A family with two or more partitions keeps its scenario
/// evidence in one file for each partition, so that two pull requests that add partitions edit no file of each other's.
/// Rows, nodes and owners are read from the build, never tracked.</summary>
internal static class CatalogFacts
{
    private static readonly Regex SafeName = new(@"\A(?:family-[a-z0-9-]+|partition-[a-z0-9-]+--[0-9a-f]+)\.tsv\z");
    private const string FamilyHeader = "family\tstanding\tcells\texclusions\tblocks\n";

    /// <summary>The facts of every registered whole-line family, from the registry's own cells and real-game check.</summary>
    internal static Dictionary<string, string> Expected() => Expected(
        FamilyRegistry.LineFamilies.Select(f => f.Name).ToList(),
        FamilyRegistry.Audited, FamilyRegistry.Cells, FamilyRegistry.IsRealGame);

    internal static Dictionary<string, string> Expected(IReadOnlyList<string> names, IReadOnlyList<AuditedFamily> audited,
        IReadOnlyList<ProofCell> cells, Func<string, (bool Real, string Why)> isRealGame) =>
        Index(Project(AbilityCatalog.Standings(names, audited, cells, isRealGame), names, cells, isRealGame));

    private static IEnumerable<(string Name, string Text)> Project(IReadOnlyDictionary<string, AbilityCatalog.Standing> standings,
        IReadOnlyList<string> names, IReadOnlyList<ProofCell> cells, Func<string, (bool Real, string Why)> isRealGame)
    {
        foreach (var id in names)
        {
            var standing = standings[id];
            var status = standing.Proved ? AbilityCatalog.FamilyProved : standing.PerCardForm;
            var blocks = standing.Blocks.Length == 0 ? "-" : standing.Blocks;
            if (standing.Family is { Info: { Form: ProofForm.Scenarios, Partitions.Count: > 1 } })
            {
                yield return ($"family-{id}.tsv", FamilyHeader + $"{id}\t{status}\tper partition\tper partition\t{blocks}\n");
                foreach (var fact in PartitionCatalogFacts.Project(id, standing, cells, test => isRealGame(test).Real))
                    yield return fact;
            }
            else
            {
                yield return ($"family-{id}.tsv", FamilyHeader +
                    FormattableString.Invariant($"{id}\t{status}\t{standing.Passing}/{standing.Required}\t{standing.Exclusions}\t{blocks}\n"));
            }
        }
    }

    internal static Dictionary<string, string> Index(IEnumerable<(string Name, string Text)> facts)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, text) in facts)
            if (!SafeName.IsMatch(name) || !files.TryAdd(name, text))
                throw new InvalidOperationException($"Invalid or duplicate catalog fact path: {name}");
        return files;
    }

    internal static IReadOnlyList<string> Differences(string folder, IReadOnlyDictionary<string, string> expected)
    {
        var actual = Read(folder);
        var differences = new List<string>();
        foreach (var (name, text) in expected)
            if (!actual.TryGetValue(name, out var path))
                differences.Add($"missing {name}");
            else if (!Matches(path, text))
                differences.Add($"changed {name}");
        var expectedNames = expected.Keys.ToHashSet(StringComparer.Ordinal);
        differences.AddRange(actual.Keys.Where(name => !expectedNames.Contains(name))
            .Select(name => $"orphan {name}"));
        differences.Sort(StringComparer.Ordinal);
        return differences;
    }

    internal static void Write(string folder, IReadOnlyDictionary<string, string> expected)
    {
        var actual = Read(folder);
        var expectedNames = expected.Keys.ToHashSet(StringComparer.Ordinal);
        Directory.CreateDirectory(folder);
        foreach (var (name, path) in actual)
            if (!expectedNames.Contains(name) && name.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
                File.Delete(path);
        foreach (var (name, text) in expected)
            if (!actual.TryGetValue(name, out var path) || !Matches(path, text))
                File.WriteAllText(Path.Combine(folder, name), text);
    }

    private static bool Matches(string path, string text) =>
        File.ReadAllText(path).ReplaceLineEndings("\n") == text;

    private static Dictionary<string, string> Read(string folder) => Directory.Exists(folder)
        ? Directory.EnumerateFileSystemEntries(folder)
            .ToDictionary(path => Path.GetFileName(path), StringComparer.Ordinal)
        : new(StringComparer.Ordinal);
}

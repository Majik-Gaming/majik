using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>The independent claims from one catalog calculation. Counts and ranks live in the reports.</summary>
internal static class CatalogFacts
{
    private static readonly Regex SafeName = new(@"\A(?:owner-[0-9a-f]{64}|family-[a-z0-9-]+|row-[0-9a-f]{12}|node-[0-9a-f]{12}-[a-z0-9-]+)\.tsv\z");

    internal static Dictionary<string, string> Expected(AbilityCatalog.Result catalog) => Index(Project(catalog));

    private static IEnumerable<(string Name, string Text)> Project(AbilityCatalog.Result catalog)
    {
        // Check all identities before filtering out rows and nodes that carry no independent claim.
        RequireUniqueIds(catalog.Rows.Select(r => r.Id), "row");
        RequireUniqueIds(catalog.Nodes.Select(n => n.Id), "node");

        foreach (var (key, owner) in catalog.Owners.Entries)
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            yield return ($"owner-{hash}.tsv", $"key\towner\n{key}\t{owner}\n");
        }

        foreach (var (id, standing) in catalog.Standings)
        {
            var owner = catalog.Owners.OwnerOfFamily(id) ?? AbilityCatalog.Unowned;
            var status = standing.Proved ? AbilityCatalog.FamilyProved : standing.Family is null ? "-" : standing.PerCardForm;
            var blocks = standing.Blocks.Length == 0 ? "-" : standing.Blocks;
            yield return ($"family-{id}.tsv", "family\tstanding\towner\treadings\tcells\texclusions\tper-card form\tblocks\n" +
                FormattableString.Invariant($"{id}\t{status}\t{owner}\t{standing.Readings}\t{standing.Passing}/{standing.Required}\t{standing.Exclusions}\t{standing.PerCardForm}\t{blocks}\n"));
        }

        foreach (var row in catalog.Rows)
        {
            var proof = row.Status is AbilityCatalog.Implemented or AbilityCatalog.NotStarted ? "-" : row.Status;
            var family = row.Family == AbilityCatalog.Unique || row.Family.StartsWith("candidate:", StringComparison.Ordinal) ? "-" : row.Family;
            var owner = row.Owner is "" or AbilityCatalog.Unowned ? "-" : row.Owner;
            if (proof != "-" || family != "-" || owner != "-")
                yield return ($"row-{row.Id}.tsv", $"row id\tfamily\towner\tproof\n{row.Id}\t{family}\t{owner}\t{proof}\n");
        }

        foreach (var node in catalog.Nodes)
            if (node.ReadingFamilies is { } families)
                foreach (var family in families)
                    yield return ($"node-{node.Id}-{family}.tsv", $"node id\tkind\tfamily\n{node.Id}\t{node.Kind}\t{family}\n");
    }

    private static void RequireUniqueIds(IEnumerable<string> ids, string kind)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
            if (!seen.Add(id))
                throw new InvalidOperationException($"Duplicate catalog {kind} ID: {id}");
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

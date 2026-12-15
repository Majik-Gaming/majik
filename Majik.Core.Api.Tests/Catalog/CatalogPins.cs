using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>
/// #6063 — what the catalog reads from the printed pool, as a tracked file one value per line:
/// <c>Majik.Core/CardData/Catalog/pins.tsv</c>. The reports are calculated on read, so nothing tracked shows that the
/// reading of a printed line changed; this file does. It holds digests and counts only, never card text. A refresh
/// rewrites it (generator <c>catalog</c> of <c>scripts/generated-tables.tsv</c>), and
/// <see cref="CatalogCalculationTests"/> fails when it is not what the build reads.
/// </summary>
internal static class CatalogPins
{
    public const string FileName = "pins.tsv";
    public const string Header = "pin\tvalue";

    /// <summary>The path of the file in the repository, as <see cref="Majik.TestSupport.Ratchet.ITree"/> names it.</summary>
    public const string RepositoryPath = "Majik.Core/CardData/Catalog/" + FileName;

    /// <summary>The lines of the file for this catalog: a digest and a count of the rows and of the node readings, and
    /// each coverage measure that counts the printed pool only.</summary>
    internal static IReadOnlyList<string> Expected(AbilityCatalog.Result catalog)
    {
        var lines = new List<string>
        {
            Header,
            Inv($"rows\t{Digest(catalog.Rows.Select(r => Inv($"{r.Id}\t{r.Text}\t{r.Kind}\t{r.Cards}\t{r.Lines}\t{r.Examples}")))}"),
            Inv($"row count\t{catalog.Rows.Count}"),
            Inv($"nodes\t{Digest(catalog.Nodes.Select(n => Inv($"{n.Id}\t{n.Kind}\t{n.Reading}\t{n.Family}\t{n.Cards}\t{n.Completes}\t{n.Examples}")))}"),
            Inv($"node count\t{catalog.Nodes.Count}"),
        };
        lines.AddRange(catalog.Summary
            .Where(m => m.Metric.Contains("node reading", StringComparison.Ordinal)
                || m.Metric.StartsWith("cards wholly covered", StringComparison.Ordinal))
            .Select(m => Inv($"coverage: {m.Metric}\t{m.Done}/{m.Total}")));
        return lines;
    }

    internal static string Path(string catalogFolder) => System.IO.Path.Combine(catalogFolder, FileName);

    internal static void Write(string catalogFolder, AbilityCatalog.Result catalog) =>
        File.WriteAllText(Path(catalogFolder), string.Concat(Expected(catalog).Select(l => l + "\n")), new UTF8Encoding(false));

    /// <summary>What differs between the file and what the catalog reads, one line each.</summary>
    internal static IReadOnlyList<string> Differences(string catalogFolder, AbilityCatalog.Result catalog)
    {
        var path = Path(catalogFolder);
        if (!File.Exists(path)) return [$"{RepositoryPath} does not exist"];
        var tracked = Parse(File.ReadAllText(path));
        var expected = Parse(string.Concat(Expected(catalog).Select(l => l + "\n")));
        var wrong = new List<string>();
        foreach (var (pin, value) in expected)
            if (!tracked.TryGetValue(pin, out var was)) wrong.Add($"{pin}: not in the file (the build reads {value})");
            else if (was != value) wrong.Add($"{pin}: the file has {was}, the build reads {value}");
        wrong.AddRange(tracked.Keys.Where(pin => !expected.ContainsKey(pin)).Select(pin => $"{pin}: in the file, not read by the build"));
        return wrong;
    }

    private static Dictionary<string, string> Parse(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Skip(1)
            .Select(line => line.Split('\t', 2))
            .GroupBy(parts => parts[0], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Last().Length > 1 ? g.Last()[1] : "", StringComparer.Ordinal);

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string Digest(IEnumerable<string> lines) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
}

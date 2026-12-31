namespace Majik.TestSupport;

/// <summary>
/// #5828 — a hand-kept list of exceptions as a data file instead of a C#
/// dictionary: one entry per line, tab separated, sorted ordinally by its key
/// columns, <c>#</c> comment lines at the top only.
/// <c>scripts/generated-tables.tsv</c> lists each one under the name
/// <see cref="RegistryName"/> with its key columns, and
/// <c>scripts/merge-rows.py</c> merges it row by row, so two pull requests
/// that touch different entries never need hand work. The merge is three-way:
/// an entry one side removed stays removed.
/// </summary>
public static class ExceptionList
{
    /// <summary>The name column of these rows in the registry.</summary>
    public const string RegistryName = "exceptions";

    /// <summary>
    /// The entries of the list at <paramref name="path"/> (from the repository
    /// root), each with <paramref name="columns"/> fields. Throws when the file
    /// is not sorted, holds a key twice or is malformed, so no test reads a list
    /// a bad merge left behind.
    /// </summary>
    public static IReadOnlyList<string[]> Rows(string path, int columns, int keyColumns = 1)
    {
        var text = Ratchet.Working.Read(path) ?? throw new InvalidOperationException($"{path} is missing");
        var problems = Problems(text, keyColumns, columns);
        return problems.Count == 0
            ? Ratchet.Rows(text).ToList()
            : throw new InvalidOperationException($"{path}: {string.Join("; ", problems)}");
    }

    /// <summary>
    /// <paramref name="rows"/> of a file that holds several lists, told apart by
    /// the first field. Throws on a name that is none of
    /// <paramref name="lists"/>: no test would ever read that entry.
    /// </summary>
    public static IReadOnlyList<string[]> OfLists(IReadOnlyList<string[]> rows, params string[] lists)
    {
        var unknown = rows.Select(r => r[0]).Where(name => !lists.Contains(name, StringComparer.Ordinal)).Distinct().ToList();
        return unknown.Count == 0
            ? rows
            : throw new InvalidOperationException(
                $"no list is called {string.Join(", ", unknown)}: the first field is one of {string.Join(", ", lists)}");
    }

    /// <summary>A two-column list, key to text.</summary>
    public static IReadOnlyDictionary<string, string> Texts(string path) =>
        Rows(path, 2).ToDictionary(r => r[0], r => r[1], StringComparer.Ordinal);

    /// <summary>A two-column list, key to number (an issue, or a count of sites).</summary>
    public static IReadOnlyDictionary<string, int> Numbers(string path) =>
        Rows(path, 2).ToDictionary(r => r[0], r => Number(r[1]), StringComparer.Ordinal);

    public static int Number(string field) =>
        int.Parse(field, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// What is wrong with <paramref name="text"/> as a list keyed by its first
    /// <paramref name="keyColumns"/> fields, one line each. Every entry has
    /// <paramref name="columns"/> fields, or as many as the first one when null.
    /// </summary>
    public static IReadOnlyList<string> Problems(string text, int keyColumns, int? columns = null)
    {
        var problems = new List<string>();
        var lines = text.ReplaceLineEndings("\n").Split('\n').ToList();
        if (lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        else problems.Add($"line {lines.Count}: the last line does not end");

        string[]? previous = null;
        foreach (var (line, index) in lines.Select((line, index) => (line, index)).SkipWhile(row => row.line.StartsWith('#')))
        {
            var site = $"line {index + 1}";
            if (line.Length == 0 || line.StartsWith('#'))
            {
                problems.Add($"{site}: a blank or comment line between entries: comments go at the top");
                continue;
            }

            var fields = line.Split('\t');
            columns ??= fields.Length;
            if (fields.Length != columns || columns < keyColumns || fields.Any(f => f.Length == 0))
            {
                problems.Add($"{site}: \"{line}\" does not have {columns} non-empty tab-separated fields");
                continue;
            }

            var key = fields[..keyColumns];
            if (previous is not null)
            {
                var order = Compare(previous, key);
                if (order == 0) problems.Add($"{site}: \"{string.Join(' ', key)}\" is listed twice");
                else if (order > 0) problems.Add($"{site}: \"{string.Join(' ', key)}\" is out of order: sort the entries ordinally");
            }

            previous = key;
        }

        return problems;
    }

    /// <summary>
    /// The list without the entries <paramref name="drop"/> picks. For the lists
    /// that only shrink: a regeneration removes what is no longer true.
    /// </summary>
    public static string Without(string text, Func<string[], bool> drop) =>
        string.Join('\n', text.Split('\n')
            .Where(l => l.Length == 0 || l.StartsWith('#') || !drop(l.TrimEnd('\r').Split('\t'))));

    /// <summary>The path and key columns of every list the registry names.</summary>
    public static IReadOnlyList<(string Path, int KeyColumns)> Registered(string registry) =>
        Ratchet.Rows(registry)
            .Where(r => r[0] == RegistryName)
            .Select(r => (r[1], Number(r[2])))
            .ToList();

    private static int Compare(string[] left, string[] right)
    {
        for (var i = 0; i < left.Length; i++)
        {
            var order = string.CompareOrdinal(left[i], right[i]);
            if (order != 0) return order;
        }

        return 0;
    }
}

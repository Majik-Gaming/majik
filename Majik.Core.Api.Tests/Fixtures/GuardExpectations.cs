using System.Collections.Frozen;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>Hand-written expectations, shared by guards which each read their own group.</summary>
internal static class GuardExpectations
{
    internal const string Path = "Majik.Core.Api.Tests/Fixtures/guard-expectations.tsv";

    internal sealed record Row(string Key, JsonElement Value, string? Reason);

    // A row of a group no guard reads would be a check nobody runs.
    private static readonly FrozenSet<string> Groups =
        FrozenSet.Create(StringComparer.Ordinal, "tap.activated", "tap.mana", "unbuilt.read", "unproven.deck", "unproven.cast",
            "constructed.trigger", "constructed.later", "constructed.activation", "counted.size",
            "pump.claim.enters", "pump.claim.team", "pump.claim.limited-self",
            "pump.claim.spell-team", "pump.claim.spell-trample", "pump.claim.spell-first-strike",
            "pump.read.team", "pump.read.limited-self", "pump.read.spell-team", "pump.read.spell-trample",
            "pump.read.spell-first-strike", "pump.read.spell-grant");

    internal const string SizeExample = "counted.size | Gatebreaker Ram | [2,2] | no Gate";
    private const string ClaimExample = "pump.claim.enters | Affa Guard Hound | 1";
    private const string ReadingExample = """pump.read.spell-team | ["Charge",1] | "Creatures you control get +1/+1 until end of turn." """;

    private static string AnyRow => Format(string.Join(", ", Groups.Order(StringComparer.Ordinal)),
        "unproven.cast | Memory Deluge | null | #4076")
        + $" The fields are group, key, JSON value and optional reason where supported. Rows: {SizeExample};"
        + $" {ClaimExample}; {ReadingExample}";

    private static readonly Lazy<ILookup<string, Row>> Working = new(() =>
        Read(Ratchet.Working.Read(Path) ?? throw new InvalidOperationException($"Missing {Path}. {AnyRow}")));

    internal static IEnumerable<Row> Rows(string group) => Working.Value[group];

    internal static string Format(string group, string example) =>
        $"{Path}, group {group}. Row: {example} (use tabs between fields).";

    internal static IReadOnlyDictionary<string, string> Reasons(string group, Func<string, string>? key = null,
        StringComparer? comparer = null) =>
        Reasons(Rows(group), group, key, comparer ?? StringComparer.Ordinal);

    internal static IReadOnlySet<string> Membership(string group, StringComparer comparer) =>
        Rows(group).Select(row => row.Key).ToFrozenSet(comparer);

    internal static string[] ClaimCards(string group) =>
        Rows(group).SelectMany(row => Enumerable.Repeat(row.Key, row.Value.GetInt32())).ToArray();

    // Row text a builder can paste: apostrophes and quotes of a card name stay readable.
    private static readonly JsonSerializerOptions AsWritten = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The printed lines a partition reads against its rows. A failure names each row to add or remove.</summary>
    internal static void CheckReadings(string group, IEnumerable<(string Card, int Line, string Text)> read)
    {
        var actual = read.ToArray();
        var expected = Rows(group).Select(row =>
        {
            var (card, line) = PrintedLineKey(row.Key);
            return (Card: card, Line: line, Text: row.Value.GetString()!);
        }).ToArray();
        string Written((string Card, int Line, string Text) row) => $"{group} | "
            + $"{JsonSerializer.Serialize(new object[] { row.Card, row.Line }, AsWritten)} | {JsonSerializer.Serialize(row.Text, AsWritten)}";
        var wrong = actual.Except(expected).Select(row => "read but has no row: " + Written(row))
            .Concat(expected.Except(actual).Select(row => "row but not read: " + Written(row)))
            .ToArray();
        Assert.True(wrong.Length == 0, $"{Format(group, ReadingExample)} Check each line against the printed card, then add"
            + $" or remove its row.{Environment.NewLine}{string.Join(Environment.NewLine, wrong)}");
        Assert.True(expected.Length == actual.Length, $"{Format(group, ReadingExample)} A line is read twice.");
    }

    /// <summary>
    /// The cards a partition claims against its rows, each as often as its row says. <paramref name="once"/> are cards
    /// expected once without a row. With <paramref name="rowsOnly"/>, a claim of a card with no row passes.
    /// </summary>
    internal static void CheckClaims(string group, IReadOnlyCollection<string> rows, IEnumerable<string> claimed,
        IEnumerable<string>? once = null, bool rowsOnly = false)
    {
        Assert.True(rows.Count > 0, $"No rows. {Format(group, $"{group} | Affa Guard Hound | 1")}");
        var expected = rows.GroupBy(card => card, StringComparer.Ordinal)
            .ToDictionary(card => card.Key, card => card.Count(), StringComparer.Ordinal);
        foreach (var card in once ?? []) expected.TryAdd(card, 1);
        var found = claimed.GroupBy(card => card, StringComparer.Ordinal)
            .ToDictionary(card => card.Key, card => card.Count(), StringComparer.Ordinal);
        var wrong = (rowsOnly ? expected.Keys : expected.Keys.Union(found.Keys))
            .Where(card => expected.GetValueOrDefault(card) != found.GetValueOrDefault(card))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.True(wrong.Length == 0, string.Join("; ", wrong.Select(card =>
                $"{card}: expected {expected.GetValueOrDefault(card)}, claimed {found.GetValueOrDefault(card)}"))
            + $". {Format(group, $"{group} | {wrong.FirstOrDefault()} | 1")} The number counts the card's claims in the partition.");
    }

    internal static (string Card, int Line) PrintedLineKey(string key)
    {
        using var json = JsonDocument.Parse(key);
        if (json.RootElement.ValueKind == JsonValueKind.Array
            && json.RootElement.GetArrayLength() == 2
            && json.RootElement[0].ValueKind == JsonValueKind.String
            && json.RootElement[0].GetString() is { } card && !string.IsNullOrWhiteSpace(card) && card == card.Trim()
            && IsInt(json.RootElement[1], out var line) && line > 0)
            return (card, line);
        throw new InvalidOperationException($"Invalid printed-line key {key}. {Format("pump.read", ReadingExample)}");
    }

    internal static void OnlyShrinks(string group, IReadOnlyDictionary<string, string> working,
        string legacyFile, string legacyMember, string example, Func<string, string>? key = null)
    {
        var rises = Ratchet.Rises(group, tree =>
        {
            if (tree.Read(Path) is { } text)
                return Reasons(Read(text)[group], group, key, StringComparer.Ordinal).Keys
                    .ToDictionary(key => key, _ => 1, StringComparer.Ordinal);

            // Until the migration is on main, compare the full key and reason from the actual old source.
            var old = LegacyReasons(tree.Read(legacyFile), legacyFile, legacyMember);
            Assert.Equal(old.OrderBy(row => row.Key, StringComparer.Ordinal),
                working.OrderBy(row => row.Key, StringComparer.Ordinal));
            return old.Keys.ToDictionary(key => key, _ => 1, StringComparer.Ordinal);
        });
        Assert.True(rises.Count == 0, $"{Format(group, example)} {string.Join(Environment.NewLine, rises)}");
    }

    private static FrozenDictionary<string, string> Reasons(IEnumerable<Row> rows, string group, Func<string, string>? key,
        StringComparer comparer) =>
        rows.ToFrozenDictionary(row => key?.Invoke(row.Key) ?? row.Key, row =>
        {
            if (row.Value.ValueKind != JsonValueKind.Null || string.IsNullOrWhiteSpace(row.Reason))
                throw new InvalidOperationException($"{group}/{row.Key} needs a valid key, null payload and a reason. {AnyRow}");
            return row.Reason;
        }, comparer);

    internal static (string First, string Second) Pair(string key)
    {
        using var json = JsonDocument.Parse(key);
        if (json.RootElement.ValueKind == JsonValueKind.Array
            && json.RootElement.EnumerateArray().ToArray() is [var first, var second]
            && first.ValueKind == JsonValueKind.String && second.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(first.GetString()) && !string.IsNullOrWhiteSpace(second.GetString()))
            return (first.GetString()!, second.GetString()!);
        throw new InvalidOperationException($"{key} needs two nonblank strings as its key, "
            + $"e.g. [\"Generous Ent\",\"Forestcycling\"]. {AnyRow}");
    }

    internal static ILookup<string, Row> Read(string text)
    {
        var keys = new HashSet<(string Group, string Key)>();
        var constructedKeys = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var printedKeys = new HashSet<(string Card, int Line)>();
        var rows = new List<(string Group, Row Row)>();
        foreach (var fields in Ratchet.Rows(text))
        {
            if (fields.Length is < 3 or > 4 || fields.Any(string.IsNullOrWhiteSpace)
                || !Groups.Contains(fields[0])
                || fields[1] != fields[1].Trim() || !keys.Add((fields[0], fields[1])))
                throw new InvalidOperationException($"Invalid or duplicate row: {string.Join(" | ", fields)}. {AnyRow}");
            try
            {
                using var value = JsonDocument.Parse(fields[2]);
                var row = new Row(fields[1], value.RootElement.Clone(), fields.Length == 4 ? fields[3] : null);
                if (fields[0].StartsWith("constructed.", StringComparison.Ordinal))
                    ValidateConstructed(fields[0], row, constructedKeys);
                else if (fields[0] == "counted.size")
                    Require(fields[0], row, SizeExample, row.Value.ValueKind == JsonValueKind.Array
                        && row.Value.GetArrayLength() == 2 && IsInt(row.Value[0], out _) && IsInt(row.Value[1], out _));
                else if (fields[0].StartsWith("pump.claim.", StringComparison.Ordinal))
                    Require(fields[0], row, ClaimExample, row.Reason is null
                        && IsInt(row.Value, out var multiplicity) && multiplicity > 0);
                else if (fields[0].StartsWith("pump.read.", StringComparison.Ordinal))
                    Require(fields[0], row, ReadingExample, row.Reason is null
                        && row.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(row.Value.GetString())
                        && printedKeys.Add(PrintedLineKey(row.Key)));
                rows.Add((fields[0], row));
            }
            catch (JsonException exception)
            {
                throw new InvalidOperationException($"Invalid JSON for {fields[0]}/{fields[1]}. {AnyRow}", exception);
            }
        }
        return rows.ToLookup(entry => entry.Group, entry => entry.Row, StringComparer.Ordinal);
    }

    private static bool IsInt(JsonElement value, out int number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number);
    }

    private static void Require(string group, Row row, string example, bool valid)
    {
        if (!valid)
            throw new InvalidOperationException($"Invalid or duplicate {group}/{row.Key}. {Format(group, example)}");
    }

    private static void ValidateConstructed(string group, Row row, Dictionary<string, HashSet<string>> keys)
    {
        if (!keys.TryGetValue(group, out var names))
            keys.Add(group, names = new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var needsReason = group == "constructed.later";
        var valid = needsReason
            ? row.Value.ValueKind == JsonValueKind.Null && !string.IsNullOrWhiteSpace(row.Reason)
            : row.Value.ValueKind == JsonValueKind.True && row.Reason is null;
        if (!valid || !names.Add(row.Key))
        {
            var example = needsReason ? "constructed.later | Flashback | null | #6320"
                : group == "constructed.trigger" ? "constructed.trigger | Cascade | true"
                : "constructed.activation | Crew | true";
            throw new InvalidOperationException($"Invalid or duplicate {group}/{row.Key}. {Format(group, example)}");
        }
    }

    private static Dictionary<string, string> LegacyReasons(string? text, string file, string member)
    {
        var declaration = $@"\b{member} = new\(StringComparer\.Ordinal\)\s*\{{(?<body>.*?)\n\s*\}};";
        var body = Regex.Match(text ?? "", declaration, RegexOptions.Singleline);
        if (!body.Success) throw new InvalidOperationException($"Missing migration baseline {file}/{member}.");

        const string literal = """("(?:[^"\\]|\\.)*")""";
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in body.Groups["body"].Value.Split('\n').Select(line => line.Trim()))
        {
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            var entry = Regex.Match(line, $@"^\[{literal}\] = {literal},$");
            if (!entry.Success) throw new InvalidOperationException($"Invalid migration baseline {file}/{member}: {line}");
            entries.Add(JsonSerializer.Deserialize<string>(entry.Groups[1].Value)!,
                JsonSerializer.Deserialize<string>(entry.Groups[2].Value)!);
        }
        return entries;
    }
}

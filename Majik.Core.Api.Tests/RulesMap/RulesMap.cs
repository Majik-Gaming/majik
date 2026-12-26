using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.RulesMap;

/// <summary>
/// #5370 — the Comprehensive Rules map: for each rule of sections 1 to 9, which engine
/// types cite it, whether a real-game test cites it too, and which board item owns the gap.
/// Built from the code and from <c>rule-owners.tsv</c>. See README.md for how citations
/// are classified and how to inspect changes.
/// Rule NUMBERS only: the rules text is not in this repository.
/// </summary>
public static partial class RulesMap
{
    public const string EvidenceVariable = "MAJIK_RULES_MAP_EVIDENCE";
    private const string InputFolder = "Majik.Core.Api.Tests/RulesMap";

    /// <summary>Names a file to write the inventory (what cites what, and the numbers that are no rule) to.</summary>
    public const string InventoryVariable = "MAJIK_RULES_MAP_INVENTORY";

    public const string NotStarted = "not started";
    public const string CitedElsewhere = "cited elsewhere";
    public const string TestedOnly = "tested only";
    public const string Implemented = "implemented";
    public const string Proved = "proved in a game";

    public const string Header = "rule\tstatus\tmechanism\towner";
    public const string OwnersHeader = "rules\towner\tnote";

    /// <summary>At most this many engine types are named in a row: those with the most citing lines, then by name.</summary>
    public const int MechanismsShown = 3;

    private static string ReadInput(Ratchet.ITree tree, string name) =>
        tree.Read($"{InputFolder}/{name}") ?? throw new InvalidOperationException($"Missing {InputFolder}/{name}.");

    public static IReadOnlyList<string> ReadRuleNumbers(Ratchet.ITree tree) =>
        ParseRuleNumbers(ReadInput(tree, "rule-numbers.txt"));

    public static IReadOnlyList<OwnerRow> ReadOwners(Ratchet.ITree tree) =>
        ParseOwners(ReadInput(tree, "rule-owners.tsv"));

    // ---- the rule list ---------------------------------------------------------

    /// <summary>The numbers of a rule list file (<c>rule-numbers.txt</c>), in file order.</summary>
    public static IReadOnlyList<string> ParseRuleNumbers(string text) =>
        [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'))];

    // ---- citations -------------------------------------------------------------

    // Leave Rule704_5a to NameCitation, but allow Markdown emphasis after a dotted number.
    private const string Number = @"[1-9]\d\d(?:\.\d+[a-z]{0,2}|(?!_))(?![a-z0-9]|\.\d)";
    private const string Suffix = @"(?:[–/-][a-z]{1,2}(?![a-z0-9])|,\s*[b-z]\b|[–-]\d{1,2}(?!\d|\.\d))*";
    private const string Marker = @"(?:CR|rules?|SBA|§)\s*:?\s*";

    // Keep the marker requirement. In particular, bare sections and unmarked
    // decimals are common in comments on versions, measurements and issues.
    private static readonly Regex Citation = new(
        $@"(?<![A-Za-z0-9]){Marker}(?<item>{Number}{Suffix})" +
        $@"(?:\s*(?:,|;|/|&|–|—|-|\band\b|\bor\b|\bto\b)\s*(?:{Marker})?(?<item>{Number}{Suffix}))*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex Item = new(
        @"^(?<number>[1-9]\d\d(?:\.\d+)?)(?<letters>[a-z]{0,2})(?<tail>[–/,-]\s*(?:[a-z]{1,2}|\d{1,2}))*",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    // A test name: Rule613_8a_..., CR704_5j, SBA_704_5.
    private static readonly Regex NameCitation = new(
        @"(?<![A-Za-z0-9])(?:CR|Rule|SBA)_?(?<a>[1-9]\d\d)_(?:(?<b>\d+)(?<letters>[a-z]{0,2})(?![a-z0-9])|(?=[A-Za-z]))",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly SearchValues<string> CitationMarkers =
        SearchValues.Create(["CR", "rule", "SBA", "§"], StringComparison.OrdinalIgnoreCase);

    /// <summary>The rule numbers a line cites, whether or not they are rules.</summary>
    public static IEnumerable<string> CitedIn(string line)
    {
        if (!line.AsSpan().ContainsAny(CitationMarkers) || !line.AsSpan().ContainsAnyInRange('1', '9')) yield break;
        foreach (Match citation in Citation.Matches(line))
        {
            foreach (Capture capture in citation.Groups["item"].Captures)
            {
                var item = Item.Match(capture.Value);
                var number = item.Groups["number"].Value;
                var letters = item.Groups["letters"].Value;
                yield return number + letters;
                if (!number.Contains('.')) continue;
                foreach (Capture tail in item.Groups["tail"].Captures)
                {
                    var last = tail.Value[1..].TrimStart();
                    if (char.IsDigit(last[0]))
                    {
                        yield return number[..4] + last;
                        continue;
                    }
                    if (letters.Length == 0) continue;
                    // The CR skips l and o. Check explicit endpoints even if
                    // invalid, but never invent those letters inside a range.
                    if (tail.Value[0] is '–' or '-' && letters.Length == 1 && (last.Length == 1 || last == "aa"))
                        for (var c = (char)(letters[0] + 1); c < (last == "aa" ? 'z' + 1 : last[0]); c++)
                            if (c is not ('l' or 'o')) yield return number + c;
                    yield return number + last;
                    letters = last;
                }
            }
        }

        foreach (Match name in NameCitation.Matches(line))
            yield return name.Groups["b"].Success
                ? $"{name.Groups["a"].Value}.{name.Groups["b"].Value}{name.Groups["letters"].Value}"
                : name.Groups["a"].Value;
    }

    // Section references are checked but give no credit to any child rule.
    private static HashSet<string> Known(IEnumerable<string> list) =>
        list.SelectMany(n => new[] { n, n[..3] }).ToHashSet(StringComparer.Ordinal);

    public static IEnumerable<string> CitationProblems(IEnumerable<string> list, Inventory inventory)
    {
        var known = Known(list);
        foreach (var (number, site) in inventory.FirstCitation)
            if (!known.Contains(number)) yield return $"{site}: {number}";
    }

    // Documentation and data can cite rules without providing evidence for
    // implementation. Keep historical quotations scoped to the exact source.
    public static IEnumerable<string> OtherCitationProblems(IEnumerable<string> list, Ratchet.ITree tree)
    {
        var known = Known(list);
        string[] folders = [.. ScannedFolders, "Majik.Bot.Probes", "Majik.Bot.Tests.Integration", "Majik.Console",
            "Majik.Core.Analyzers", "Majik.Core.SourceGen", "Majik.Server", "Majik.Server.Tests", "Majik.TestSupport",
            "data", "docs", "scripts", "tools"];
        string[] documents = ["RULES_REFERENCE.md", "CONTRIBUTING.md", "README.md", "CLAUDE.md"];
        foreach (var path in folders.SelectMany(tree.Files).Concat(documents))
        {
            if (path.StartsWith("docs/archive/", StringComparison.Ordinal) ||
                path.StartsWith("scripts/codemod/fixtures/", StringComparison.Ordinal) ||
                path.StartsWith("scripts/codemod/rules-2026/", StringComparison.Ordinal)) continue;
            if (Path.GetExtension(path) == ".cs")
            {
                // The inventory already checked these projects. The parser's
                // own fixtures deliberately include nonexistent rule numbers.
                if (KindOf(path) != Kind.None || path.StartsWith(InputFolder + "/", StringComparison.Ordinal)) continue;
            }
            else if (Path.GetExtension(path) is not (".md" or ".tsv" or ".json" or ".txt")) continue;
            var text = tree.Read(path);
            if (text == null || !text.AsSpan().ContainsAny(CitationMarkers)) continue;
            var lineNumber = 0;
            foreach (var line in text.Split('\n'))
            {
                lineNumber++;
                foreach (var number in CitedIn(line))
                {
                    if (known.Contains(number)) continue;
                    if (path == InputFolder + "/rule-owners.tsv" && number == "112.7a" &&
                        line.StartsWith('#') && line.Contains("#5308: CR 112.7a", StringComparison.Ordinal)) continue;
                    yield return $"{path}:{lineNumber}: {number}";
                }
            }
        }
    }

    // ---- types -----------------------------------------------------------------

    private static readonly Regex TypeDeclaration = new(
        @"^(?<indent>\s*)(?:\[[^\]]*\]\s*)*(?:(?:public|internal|protected|private|static|sealed|abstract|partial|readonly|unsafe|file|ref|new)\s+)*" +
        @"(?:class|struct|interface|enum|record(?:\s+(?:class|struct))?)\s+(?<name>[A-Za-z_]\w*)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// The outermost types a file declares, with the line of each. A comment above a type
    /// belongs to the type below it; any other line to the type above it.
    /// </summary>
    public static IReadOnlyList<(int Line, string Name)> OutermostTypes(string[] lines)
    {
        var all = new List<(int Line, string Name, int Indent)>();
        for (var i = 0; i < lines.Length; i++)
        {
            var m = TypeDeclaration.Match(lines[i]);
            if (m.Success) all.Add((i, m.Groups["name"].Value, m.Groups["indent"].Length));
        }

        if (all.Count == 0) return [];
        var outer = all.Min(t => t.Indent);
        return [.. all.Where(t => t.Indent == outer).Select(t => (t.Line, t.Name))];
    }

    /// <summary>The outermost type that the line <paramref name="at"/> of the file belongs to.</summary>
    public static string TypeAt(string[] lines, IReadOnlyList<(int Line, string Name)> types, int at, string fallback)
    {
        if (types.Count == 0) return fallback;
        var next = at;
        while (next < lines.Length && IsCommentOrAttribute(lines[next])) next++;
        foreach (var t in types)
            if (t.Line == next) return t.Name;
        var above = types.LastOrDefault(t => t.Line <= at);
        return above.Name ?? types[0].Name;
    }

    private static bool IsCommentOrAttribute(string line)
    {
        var t = line.TrimStart();
        return t.Length == 0 || t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith('[')
            || t.StartsWith("/*", StringComparison.Ordinal) || t.StartsWith('*');
    }

    // ---- the files -------------------------------------------------------------

    public enum Kind
    {
        /// <summary>Not scanned.</summary>
        None,
        /// <summary>An engine type: Majik.Core and Majik.Core.Api, but not a card's factory.</summary>
        Engine,
        /// <summary>A card definition (the factories under CardData/Factories).</summary>
        Card,
        /// <summary>The bot.</summary>
        Bot,
        /// <summary>A test file.</summary>
        Test,
    }

    private static readonly string[] ScannedFolders =
        ["Majik.Core", "Majik.Core.Api", "Majik.Bot", "Majik.Core.Tests", "Majik.Core.Api.Tests", "Majik.Bot.Tests"];

    /// <summary>What a file of the repository is (a path from the repository root, forward slashes).</summary>
    public static Kind KindOf(string path)
    {
        if (path.StartsWith("Majik.Core.Api.Tests/RulesMap/", StringComparison.Ordinal)) return Kind.None;
        if (path.StartsWith("Majik.Core/CardData/Factories/", StringComparison.Ordinal)) return Kind.Card;
        if (path.StartsWith("Majik.Core/", StringComparison.Ordinal)
            || path.StartsWith("Majik.Core.Api/", StringComparison.Ordinal)) return Kind.Engine;
        if (path.StartsWith("Majik.Bot/", StringComparison.Ordinal)) return Kind.Bot;
        if (path.StartsWith("Majik.Core.Tests/", StringComparison.Ordinal)
            || path.StartsWith("Majik.Core.Api.Tests/", StringComparison.Ordinal)
            || path.StartsWith("Majik.Bot.Tests/", StringComparison.Ordinal)) return Kind.Test;
        return Kind.None;
    }

    /// <summary>
    /// Whether a test file plays a real game: it holds tests, and it is in the project whose
    /// tests play through the facade, or it builds a game with the test harness.
    /// </summary>
    public static bool PlaysAGame(string path, string text) =>
        (text.Contains("[Fact", StringComparison.Ordinal) || text.Contains("[Theory", StringComparison.Ordinal)
            || text.Contains("[SlicedTheory", StringComparison.Ordinal)
            || text.Contains("[ReleaseCardTheory", StringComparison.Ordinal))
        && (path.StartsWith("Majik.Core.Api.Tests/", StringComparison.Ordinal)
            || text.Contains("TestGame", StringComparison.Ordinal)
            || text.Contains("GameBuilder", StringComparison.Ordinal)
            || text.Contains("GameFacade", StringComparison.Ordinal));

    /// <summary>What the scan found for each number that any file cites.</summary>
    public sealed class Inventory
    {
        /// <summary>For each rule, the engine types that cite it and the lines of each that do.</summary>
        public Dictionary<string, Dictionary<string, int>> EngineTypes { get; } = new(StringComparer.Ordinal);
        public HashSet<string> GameTests { get; } = new(StringComparer.Ordinal);
        public HashSet<string> OtherTests { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Cards { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Bot { get; } = new(StringComparer.Ordinal);
        public int Files { get; set; }
        public Dictionary<string, string> FirstCitation { get; } = new(StringComparer.Ordinal);

        public IEnumerable<string> Everything =>
            EngineTypes.Keys.Concat(GameTests).Concat(OtherTests).Concat(Cards).Concat(Bot).Distinct(StringComparer.Ordinal);
    }

    /// <summary>The scan of the repository at <paramref name="root"/> (default: this one).</summary>
    public static Inventory Scan(string? root = null) =>
        Scan(Ratchet.WorkingAt(root ?? Ratchet.RepoRoot()).Sources(ScannedFolders, ".cs"));

    public static Inventory Scan(IEnumerable<(string Path, string Text)> sources)
    {
        var inventory = new Inventory();
        foreach (var (path, text) in sources)
        {
            var kind = KindOf(path);
            if (kind == Kind.None) continue;
            inventory.Files++;
            var f = Read(path, text.ReplaceLineEndings("\n"), kind, inventory);
            foreach (var number in f.Numbers)
            {
                switch (f.Kind)
                {
                    case Kind.Engine:
                        if (!inventory.EngineTypes.TryGetValue(number.Key, out var types))
                            inventory.EngineTypes[number.Key] = types = new Dictionary<string, int>(StringComparer.Ordinal);
                        foreach (var (type, lines) in number.Value) types[type] = types.GetValueOrDefault(type) + lines;
                        break;
                    case Kind.Card: inventory.Cards.Add(number.Key); break;
                    case Kind.Bot: inventory.Bot.Add(number.Key); break;
                    default: (f.PlaysAGame ? inventory.GameTests : inventory.OtherTests).Add(number.Key); break;
                }
            }
        }

        return inventory;
    }

    private sealed record FileFinding(Kind Kind, bool PlaysAGame, Dictionary<string, Dictionary<string, int>> Numbers);

    private static FileFinding Read(string relative, string text, Kind kind, Inventory inventory)
    {
        var lines = text.Split('\n');
        var numbers = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        IReadOnlyList<(int Line, string Name)>? types = null;
        var fallback = Path.GetFileNameWithoutExtension(relative);
        for (var i = 0; i < lines.Length; i++)
        {
            string? type = null;
            foreach (var number in CitedIn(lines[i]))
            {
                if (!inventory.FirstCitation.ContainsKey(number)) inventory.FirstCitation.Add(number, $"{relative}:{i + 1}");
                if (!number.Contains('.')) continue;
                if (!numbers.TryGetValue(number, out var set)) numbers[number] = set = new Dictionary<string, int>(StringComparer.Ordinal);
                if (kind == Kind.Engine)
                {
                    types ??= OutermostTypes(lines);
                    type ??= TypeAt(lines, types, i, fallback);
                    set[type] = set.GetValueOrDefault(type) + 1;
                }
            }
        }

        return new FileFinding(kind, kind == Kind.Test && PlaysAGame(relative, text), numbers);
    }

    // ---- owners ----------------------------------------------------------------

    /// <summary>One row of rule-owners.tsv.</summary>
    public sealed record OwnerRow(string Rules, string Owner, string Note);

    public static IReadOnlyList<OwnerRow> ParseOwners(string text) =>
        [.. text.Split('\n').Select(l => l.TrimEnd('\r'))
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split('\t'))
            .Where(c => c[0] != "rules")
            .Select(c => new OwnerRow(c[0].Trim(), c.Length > 1 ? c[1].Trim() : "", c.Length > 2 ? c[2].Trim() : ""))];

    /// <summary>
    /// The rules an owners row names: one rule and its lettered subrules ("704.5": 704.5 and
    /// 704.5a to 704.5aa), a section ("612": every rule 612.x), or a range of the list ("A-B"). Empty
    /// and a problem when a number named is not in the list.
    /// </summary>
    public static (IReadOnlyList<string> Rules, string? Problem) Named(string key, IReadOnlyList<string> list)
    {
        var parts = key.Split('-');
        if (parts.Length == 2)
        {
            var from = IndexOf(list, parts[0]);
            var to = IndexOf(list, parts[1]);
            if (from < 0) return ([], $"{parts[0]} is not a rule");
            if (to < 0) return ([], $"{parts[1]} is not a rule");
            if (to < from) return ([], $"{key} runs backwards");
            return ([.. list.Skip(from).Take(to - from + 1)], null);
        }

        if (parts.Length != 1) return ([], $"\"{key}\" is neither a rule, a section nor a range");
        if (Regex.IsMatch(key, @"^[1-9]\d\d$"))
        {
            var section = list.Where(r => r.StartsWith(key + ".", StringComparison.Ordinal)).ToList();
            return section.Count == 0 ? ([], $"{key} is not a section of the list") : (section, null);
        }

        if (IndexOf(list, key) < 0) return ([], $"{key} is not a rule");
        return ([.. list.Where(r => r == key || (r.StartsWith(key, StringComparison.Ordinal) && IsLetters(r, key.Length)))], null);
    }

    private static int IndexOf(IReadOnlyList<string> list, string number)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i] == number) return i;
        return -1;
    }

    private static bool IsLetters(string rule, int from) => rule.Length > from && rule.Skip(from).All(char.IsAsciiLetterLower);

    /// <summary>What is wrong with the owners file: a name that is not in the rule list, a missing owner.</summary>
    public static IReadOnlyList<string> OwnerProblems(IReadOnlyList<OwnerRow> owners, IReadOnlyList<string> list)
    {
        var problems = new List<string>();
        foreach (var row in owners)
        {
            var (_, problem) = Named(row.Rules, list);
            if (problem is not null) problems.Add($"rule-owners.tsv: {row.Rules}\t{row.Owner}: {problem}");
            if (!Regex.IsMatch(row.Owner, @"^[A-Za-z0-9._/-]*#\d+$"))
                problems.Add($"rule-owners.tsv: {row.Rules}: the owner \"{row.Owner}\" is not an item (#1234 or repo#1234)");
        }

        return problems;
    }

    // ---- the table ---------------------------------------------------------------

    public sealed record Row(string Rule, string Status, string Mechanism, string Owner);

    public static IReadOnlyList<Row> Build(Ratchet.ITree tree) =>
        Build(ReadRuleNumbers(tree), ReadOwners(tree), Scan(tree.Sources(ScannedFolders, ".cs")));

    /// <summary>The status of a rule from what cites it.</summary>
    public static string StatusOf(string rule, Inventory inventory)
    {
        var engine = inventory.EngineTypes.ContainsKey(rule);
        var game = inventory.GameTests.Contains(rule);
        if (engine && game) return Proved;
        if (engine) return Implemented;
        if (game) return TestedOnly;
        return inventory.Cards.Contains(rule) || inventory.Bot.Contains(rule) || inventory.OtherTests.Contains(rule)
            ? CitedElsewhere
            : NotStarted;
    }

    public static IReadOnlyList<Row> Build(IReadOnlyList<string> list, IReadOnlyList<OwnerRow> owners, Inventory inventory)
    {
        var ownersOf = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var row in owners)
        {
            foreach (var rule in Named(row.Rules, list).Rules)
            {
                if (!ownersOf.TryGetValue(rule, out var set))
                    ownersOf[rule] = set = new SortedSet<string>(Comparer<string>.Create(OwnerOrder));
                set.Add(row.Owner);
            }
        }

        return [.. list.Select(rule =>
        {
            var status = StatusOf(rule, inventory);
            var types = inventory.EngineTypes.TryGetValue(rule, out var t)
                ? t.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key).ToList()
                : [];
            var mechanism = string.Join("; ", types.Take(MechanismsShown)) + (types.Count > MechanismsShown ? "; ..." : "");
            // An owner is named for a gap: a proved rule has none to name.
            var owner = status != Proved && ownersOf.TryGetValue(rule, out var o) ? string.Join("; ", o) : "";
            return new Row(rule, status, mechanism, owner);
        })];
    }

    private static int OwnerOrder(string a, string b)
    {
        var na = long.TryParse(a[(a.LastIndexOf('#') + 1)..], out var x) ? x : long.MaxValue;
        var nb = long.TryParse(b[(b.LastIndexOf('#') + 1)..], out var y) ? y : long.MaxValue;
        var byNumber = na.CompareTo(nb);
        return byNumber != 0 ? byNumber : string.CompareOrdinal(a, b);
    }

    public static string Format(IReadOnlyList<Row> rows)
    {
        var text = new StringBuilder(Header).Append('\n');
        foreach (var r in rows) text.Append(r.Rule).Append('\t').Append(r.Status).Append('\t').Append(r.Mechanism).Append('\t').Append(r.Owner).Append('\n');
        return text.ToString();
    }

    public sealed record Change(string Rule, string Kind, Row? Before, Row? After);

    private static readonly string[] StatusOrder = [NotStarted, CitedElsewhere, TestedOnly, Implemented, Proved];
    private const string ChangesHeader = "change\trule\tstatus before\tstatus after\tmechanism before\tmechanism after\towner before\towner after";

    public static IReadOnlyList<Change> Changes(IReadOnlyList<Row> before, IReadOnlyList<Row> after)
    {
        var oldRows = before.ToDictionary(row => row.Rule, StringComparer.Ordinal);
        var newRows = after.ToDictionary(row => row.Rule, StringComparer.Ordinal);
        var changes = new List<Change>();
        foreach (var rule in oldRows.Keys.Union(newRows.Keys, StringComparer.Ordinal))
        {
            var oldRow = oldRows.GetValueOrDefault(rule);
            var newRow = newRows.GetValueOrDefault(rule);
            if (oldRow == newRow) continue;

            var kind = newRow is null ? "LOST" : oldRow is null ? "ADDED" :
                Math.Sign(Array.IndexOf(StatusOrder, newRow.Status) - Array.IndexOf(StatusOrder, oldRow.Status)) switch
                {
                    -1 => "LOST",
                    1 => "GAINED",
                    _ => "CHANGED",
                };
            changes.Add(new Change(rule, kind, oldRow, newRow));
        }

        return [.. changes.OrderBy(change => change.Kind switch { "LOST" => 0, "CHANGED" => 2, _ => 1 })];
    }

    public static string FormatChanges(Ratchet.ITree? baseTree, IReadOnlyList<Row> after)
    {
        if (baseTree is null) return $"# not compared ({Ratchet.BaseVariable}=none)\n";

        var text = new StringBuilder(ChangesHeader).Append('\n');
        foreach (var change in Changes(Build(baseTree), after))
            text.AppendJoin('\t', change.Kind, change.Rule, change.Before?.Status ?? "absent",
                change.After?.Status ?? "removed", change.Before?.Mechanism, change.After?.Mechanism,
                change.Before?.Owner, change.After?.Owner).Append('\n');
        return text.ToString();
    }

    /// <summary>
    /// The inventory as text: how many rules each kind of file cites, the rules by who
    /// cites them, and the numbers cited that are no rule of the list.
    /// </summary>
    public static string Describe(IReadOnlyList<string> list, Inventory inventory)
    {
        var rules = new HashSet<string>(list, StringComparer.Ordinal);
        int Count(IEnumerable<string> numbers) => numbers.Count(rules.Contains);
        var engine = inventory.EngineTypes.Keys.ToHashSet(StringComparer.Ordinal);
        var tests = inventory.GameTests.Concat(inventory.OtherTests).ToHashSet(StringComparer.Ordinal);
        var text = new StringBuilder();
        text.AppendLine($"files scanned\t{inventory.Files}");
        text.AppendLine($"rules in the list\t{list.Count}");
        text.AppendLine($"rules cited by engine types\t{Count(engine)}");
        text.AppendLine($"rules cited by card definitions\t{Count(inventory.Cards)}");
        text.AppendLine($"rules cited by the bot\t{Count(inventory.Bot)}");
        text.AppendLine($"rules cited by real-game tests\t{Count(inventory.GameTests)}");
        text.AppendLine($"rules cited by other tests\t{Count(inventory.OtherTests)}");
        text.AppendLine($"rules cited by an engine type and a real-game test\t{Count(engine.Intersect(inventory.GameTests))}");
        text.AppendLine($"rules cited by an engine type and no test of any kind\t{Count(engine.Except(tests))}");
        text.AppendLine($"rules cited by a test and no engine type\t{Count(tests.Except(engine))}");
        text.AppendLine($"rules cited by nothing\t{list.Count(r => StatusOf(r, inventory) == NotStarted)}");
        var unlisted = inventory.Everything.Where(n => !rules.Contains(n)).Order(StringComparer.Ordinal).ToList();
        text.AppendLine($"numbers cited that are no rule of the list\t{unlisted.Count}");
        foreach (var n in unlisted) text.AppendLine($"  {n}");
        return text.ToString();
    }
}

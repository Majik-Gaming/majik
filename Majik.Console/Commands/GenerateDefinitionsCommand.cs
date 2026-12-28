using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;

namespace Majik.Console.Commands;

/// <summary>
/// <c>generate-definitions</c> (#4625): writes, checks and regenerates the files under
/// <c>Majik.Core/CardData/Defined/Generated/</c>, one for each card. The files are what
/// <see cref="DefinitionGenerator"/> and <see cref="DefinitionSource"/> make of the embedded card data.
/// </summary>
public static partial class GenerateDefinitionsCommand
{
    public const string HelpText =
        """
        generate-definitions (--card <name>... | --family <id> --awaiting | --line0 --awaiting | --existing)
                             [--check] [--form cs|data] [--out <folder>] [--report <file>]

          Writes the card definition of each selected card to Majik.Core/CardData/Defined/Generated/<Class>.cs,
          and reports the cards written and the cards refused, with the reasons.

          --card <name>   One card of the pool; repeatable.
          --family <id>   With --awaiting: the cards with a rules line that this family reads, by its name or id (line.<name>).
          --line0         With --awaiting: the cards with no rules text.
          --awaiting      The new cards that have no definition yet.
          --existing      Every file already there; a card that no longer generates loses its file.
          --check         Write and delete nothing; exit 1 when a file differs from what would be written.
          --form cs|data  Choose C# or canonical definition text. Data requires --out outside the repository.
          --out <folder>  Another folder for the files.
          --report <file> Also write the report to this file.
        """;

    [GeneratedRegex(@"line \d+")]
    private static partial Regex LineNumber();

    public static Task<int> RunAsync(string[] args) => Task.FromResult(Run(args, System.Console.Out));

    /// <summary>What the generator makes of these rows: the cards written and the cards refused.</summary>
    internal static (IReadOnlyList<GeneratedCard> Written, IReadOnlyList<(string Card, string Reason)> Refused) Generate(
        IEnumerable<CardEntity> rows)
    {
        var written = new List<GeneratedCard>();
        var refused = new List<(string, string)>();
        // Two cards of one run cannot share a class (or, on a file system that ignores case, a file).
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var result = DefinitionGenerator.Generate(row);
            if (result.Card is not { } card) refused.Add((row.Name, string.Join("; ", result.Refusals)));
            else if (!names.TryAdd(card.ClassName, card.Card))
                refused.Add((row.Name, $"its class name '{card.ClassName}' is that of {names[card.ClassName]}"));
            else written.Add(card);
        }
        return (written, refused);
    }

    internal static int Run(string[] args, TextWriter output)
    {
        var cards = new List<string>();
        string? family = null, folder = null, reportFile = null;
        var form = DefinitionFiles.ActiveForm;
        bool awaiting = false, line0 = false, existing = false, check = false;
        for (var i = 0; i < args.Length; i++)
        {
            string? Value() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i])
            {
                case "--card" when Value() is { } value: cards.Add(value); break;
                case "--family" when Value() is { } value: family = value; break;
                case "--out" when Value() is { } value: folder = value; break;
                case "--report" when Value() is { } value: reportFile = value; break;
                case "--form":
                    var formName = Value();
                    if (formName is not ("cs" or "data"))
                        return Usage(output, "choose --form cs or --form data");
                    form = formName == "data" ? DefinitionForm.Data : DefinitionForm.CSharp;
                    break;
                case "--awaiting": awaiting = true; break;
                case "--line0": line0 = true; break;
                case "--existing": existing = true; break;
                case "--check": check = true; break;
                default: return Usage(output, $"unknown or incomplete option '{args[i]}'");
            }
        }

        var selections = (cards.Count > 0 ? 1 : 0) + (family is not null ? 1 : 0) + (line0 ? 1 : 0) + (existing ? 1 : 0);
        if (selections != 1 || awaiting != (family is not null || line0))
            return Usage(output, "choose one of --card, --family with --awaiting, --line0 with --awaiting, --existing");

        WholeLineFamily? reader = null;
        if (family is not null)
        {
            reader = NodeFamilyRegistry.Discover(typeof(WholeLineFamily).Assembly).OfType<WholeLineFamily>()
                .SingleOrDefault(f => f.Id == family || f.Name == family);
            if (reader is null) return Usage(output, $"no whole-line family '{family}'");
        }

        if (form != DefinitionFiles.ActiveForm && (folder is null || !DefinitionFiles.IsOutsideRepository(folder)))
            return Usage(output, "an alternate form needs --out outside the repository");
        folder ??= DefaultFolder();
        if (folder is null) return Usage(output, "Majik.sln not found above the working folder: pass --out");

        using var report = new StringWriter();
        int exit;
        try
        {
            var files = new DefinitionFiles(Path.GetFullPath(folder), form);
            var inventory = files.Scan();
            exit = existing
                ? Regenerate(files, inventory, check, report)
                : Write(files, inventory, check, report, cards, reader, line0);
        }
        catch (FormatException error)
        {
            report.WriteLine($"error: {error.Message}");
            exit = 1;
        }
        output.Write(report.ToString());
        if (!check && reportFile is not null) File.WriteAllText(reportFile, report.ToString());
        return exit;
    }

    private static int Usage(TextWriter output, string problem)
    {
        output.WriteLine($"error: {problem}");
        output.WriteLine(HelpText);
        return 2;
    }

    private static string? DefaultFolder()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var folder = new DirectoryInfo(start); folder is not null; folder = folder.Parent)
                if (File.Exists(Path.Combine(folder.FullName, "Majik.sln")))
                    return Path.Combine(folder.FullName, DefinitionFiles.DirectoryPath);
        return null;
    }

    private static int Write(DefinitionFiles files, IReadOnlyDictionary<string, DefinitionFiles.Existing> inventory,
        bool check, TextWriter report, List<string> named, WholeLineFamily? family, bool line0)
    {
        var repo = EmbeddedCardRepository.Shared;
        var rows = new List<CardEntity>();
        var missing = 0;
        foreach (var name in named.Distinct(StringComparer.Ordinal))
        {
            if (repo.GetByName(name) is { } row && row.Name == name)
            {
                rows.Add(row);
                continue;
            }
            report.WriteLine($"error: no card of the pool is named {name}");
            missing++;
        }
        if (named.Count == 0)
        {
            rows.AddRange(repo.Search(null, implementedOnly: false, limit: int.MaxValue)
                .Where(row => NewCards.AwaitsDefinition(row.Name))
                .Where(row =>
                {
                    var lines = PrintedLines.Of(row).Where(l => l.Number > 0).ToList();
                    return line0 ? lines.Count == 0 : lines.Any(l => family!.Read(row, l.RecordText) is not null);
                }));
        }
        rows.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        var (cards, refused) = Generate(rows);
        return Store(files, inventory, cards, refused, check, report, removeRefused: false) || missing > 0 ? 1 : 0;
    }

    private static int Regenerate(DefinitionFiles files, IReadOnlyDictionary<string, DefinitionFiles.Existing> inventory,
        bool check, TextWriter report)
    {
        var repo = EmbeddedCardRepository.Shared;
        var rows = inventory.Keys.Select(name => repo.GetByName(name) is { } row && row.Name == name
            ? row : throw new FormatException($"{Path.GetFileName(inventory[name].Path)}: no card of the pool is named {name}"));
        var (cards, refused) = Generate(rows);
        return Store(files, inventory, cards, refused, check, report, removeRefused: true) ? 1 : 0;
    }

    private static bool Store(DefinitionFiles files, IReadOnlyDictionary<string, DefinitionFiles.Existing> inventory,
        IReadOnlyList<GeneratedCard> cards, IReadOnlyList<(string Card, string Reason)> refused,
        bool check, TextWriter report, bool removeRefused)
    {
        files.ValidateTargets(cards, inventory);
        var written = 0;
        var deleted = 0;
        foreach (var card in cards)
        {
            var target = files.PathOf(card.ClassName);
            var old = inventory.GetValueOrDefault(card.Card);
            var renamed = old.Path is not null && old.Path != target;
            var bytes = files.Write(card);
            if (!renamed && old.Bytes is not null && old.Bytes.AsSpan().SequenceEqual(bytes)) continue;
            if (!check)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var caseOnly = renamed && OperatingSystem.IsWindows()
                    && string.Equals(old.Path, target, StringComparison.OrdinalIgnoreCase);
                if (caseOnly) File.Move(old.Path!, target);
                File.WriteAllBytes(target, bytes);
                if (renamed && !caseOnly) File.Delete(old.Path!);
            }
            if (renamed) Removed(card.Card, old.Path!);
            report.WriteLine($"{(check ? "differs" : "written")}\t{card.Card}\t{Path.GetFileName(target)}");
            written++;
        }
        if (removeRefused)
            foreach (var (name, _) in refused)
                if (inventory.TryGetValue(name, out var file))
                {
                    if (!check) File.Delete(file.Path);
                    Removed(name, file.Path);
                }

        Refusals(report, refused);
        var removals = removeRefused || deleted > 0 ? $", {deleted} {(check ? "to delete" : "deleted")}" : "";
        report.WriteLine($"generate-definitions: {written} {(check ? "differ" : "written")}, {cards.Count - written} unchanged, " +
            $"{refused.Count} refused{removals}.");
        return check && written + deleted > 0;

        void Removed(string name, string path)
        {
            deleted++;
            report.WriteLine($"{(check ? "to delete" : "deleted")}\t{name}\t{Path.GetFileName(path)}");
        }
    }

    private static void Refusals(TextWriter report, IReadOnlyList<(string Card, string Reason)> refused)
    {
        if (refused.Count == 0) return;
        foreach (var (card, reason) in refused) report.WriteLine($"refused\t{card}\t{reason}");
        report.WriteLine("refused by reason:");
        // Two lines of a card refused alike are one reason, in whichever order the lines are.
        static string Shared(string reason) =>
            string.Join("; ", LineNumber().Replace(reason, "a line").Split("; ").Distinct().Order(StringComparer.Ordinal));
        foreach (var group in refused.GroupBy(r => Shared(r.Reason), StringComparer.Ordinal)
                     .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
            report.WriteLine($"  {group.Count()}\t{group.Key}");
    }
}

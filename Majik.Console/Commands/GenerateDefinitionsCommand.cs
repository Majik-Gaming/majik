using System.Text;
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
                             [--check] [--out <folder>] [--report <file>]

          Writes the card definition of each selected card to Majik.Core/CardData/Defined/Generated/<Class>.cs,
          and reports the cards written and the cards refused, with the reasons.

          --card <name>   One card of the pool; repeatable.
          --family <id>   With --awaiting: the cards with a rules line that this family reads (combat-keyword, prowess).
          --line0         With --awaiting: the cards with no rules text.
          --awaiting      The new cards that have no definition yet.
          --existing      Every file already there; a card that no longer generates loses its file.
          --check         Write and delete nothing; exit 1 when a file differs from what would be written.
          --out <folder>  Another folder for the files.
          --report <file> Also write the report to this file.
        """;

    [GeneratedRegex(@"public const string CardName = ""((?:\\.|[^""\\])*)"";")]
    private static partial Regex CardNameLine();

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

        folder ??= DefaultFolder();
        if (folder is null) return Usage(output, "Majik.sln not found above the working folder: pass --out");

        using var report = new StringWriter();
        var exit = existing
            ? Regenerate(folder, check, report)
            : Write(folder, check, report, cards, reader, line0);
        output.Write(report.ToString());
        if (reportFile is not null) File.WriteAllText(reportFile, report.ToString());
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
                    return Path.Combine(folder.FullName, "Majik.Core", "CardData", "Defined", "Generated");
        return null;
    }

    private static int Write(string folder, bool check, TextWriter report, List<string> named, WholeLineFamily? family, bool line0)
    {
        var repo = EmbeddedCardRepository.Shared;
        var rows = new List<CardEntity>();
        var missing = 0;
        foreach (var name in named)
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
        int written = 0, unchanged = 0;
        foreach (var card in cards)
        {
            if (Store(Path.Combine(folder, card.ClassName + ".cs"), DefinitionSource.Write(card), check))
            {
                written++;
                report.WriteLine($"{(check ? "differs" : "written")}\t{card.Card}\t{card.ClassName}.cs");
            }
            else unchanged++;
        }
        Refusals(report, refused);
        report.WriteLine($"generate-definitions: {written} {(check ? "differ" : "written")}, {unchanged} unchanged, {refused.Count} refused.");
        return missing > 0 || check && written > 0 ? 1 : 0;
    }

    private static int Regenerate(string folder, bool check, TextWriter report)
    {
        var repo = EmbeddedCardRepository.Shared;
        var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.cs").Order(StringComparer.Ordinal).ToList() : [];
        int written = 0, unchanged = 0, deleted = 0;
        var refused = new List<(string Card, string Reason)>();
        foreach (var path in files)
        {
            var match = CardNameLine().Match(File.ReadAllText(path));
            if (!match.Success)
            {
                report.WriteLine($"error: {Path.GetFileName(path)} declares no CardName: it is no generated definition");
                return 1;
            }
            var name = Regex.Unescape(match.Groups[1].Value);
            var result = repo.GetByName(name) is { } row && row.Name == name
                ? DefinitionGenerator.Generate(row)
                : new GenerationResult(null, ["it is no card of the pool"]);
            var target = result.Card is { } card ? Path.Combine(folder, card.ClassName + ".cs") : null;
            if (target != path)
            {
                deleted++;
                report.WriteLine($"{(check ? "to delete" : "deleted")}\t{name}\t{Path.GetFileName(path)}");
                if (!check) File.Delete(path);
            }
            if (result.Card is null)
            {
                refused.Add((name, string.Join("; ", result.Refusals)));
                continue;
            }
            if (Store(target!, DefinitionSource.Write(result.Card), check))
            {
                written++;
                report.WriteLine($"{(check ? "differs" : "written")}\t{name}\t{result.Card.ClassName}.cs");
            }
            else unchanged++;
        }
        Refusals(report, refused);
        report.WriteLine($"generate-definitions: {written} {(check ? "differ" : "written")}, {unchanged} unchanged, " +
            $"{refused.Count} refused, {deleted} {(check ? "to delete" : "deleted")}.");
        return check && written + deleted > 0 ? 1 : 0;
    }

    // Whether the file differs from the text; writes it unless this is a check.
    private static bool Store(string path, string text, bool check)
    {
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return false;
        if (!check)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
        return true;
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

using System.Reflection;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;

namespace Majik.Console.Commands;

/// <summary>
/// <c>replace-factories</c>: which hand-written card factories the definition generator can replace, and the
/// replacement, one card (or one factory file that registers several) as a unit. It has no generator of its own:
/// <see cref="DefinitionGenerator"/> decides and the shared output contract writes, as for
/// <c>generate-definitions</c>. The claims of the families live in the test assembly, so a test writes them to the
/// file <c>--claims</c> reads (<c>ReplaceFactoriesClaimsTests</c>).
/// </summary>
public static partial class ReplaceFactoriesCommand
{
    public const string HelpText =
        """
        replace-factories (--report | --apply) [options]

          --report               Every hand-written card: admitted, or every reason it is refused.
          --apply                Writes the definitions of a cohort and removes its factory, card JSON,
                                 golden file and hand-kept list rows. Only admitted cards are touched.
          --compared <file>      Needed by --apply: the comparison of the cohort on both routes, written by
                                 MAJIK_COMPARE_CARDS=<file> MAJIK_COMPARE_OUT=<file> dotnet test
                                 Majik.Core.Api.Tests --filter FullyQualifiedName~RouteComparisonTests.
                                 A card it does not name is refused. So is a card that plays differently, or
                                 has an ability no game used, unless --explained gives the reason.
          --explained <file>     Card and reason, tab separated: a difference the rules explain, or an ability
                                 read by eye. The reasons go into the pull request.
          --claims <file>        Also refuse a card with a line no family claims: card, line and citation,
                                 tab separated. Written by MAJIK_CLAIMS_OUT=<file> dotnet test
                                 Majik.Core.Api.Tests --filter FullyQualifiedName~ReplaceFactoriesClaimsTests.
                                 A proof may play a card only once it has a definition: after --apply,
                                 GeneratedDefinitionGuardTests names every converted line left unclaimed.
          --cards <file>         The cohort of --apply: one card name on each line.
          --family <id>          The cohort: the admitted cards with a line this family reads.
          --all-admitted         The cohort: every admitted card.
          --max <n>              At most this many cards of the cohort, in name order.
          --out <file>           Also write the report to this file.
        """;

    /// <summary>One name a factory class registers.</summary>
    internal sealed record HandWrittenCard(string Card, string TypeName, string? File, Type? Registration = null);

    /// <summary>What the command makes of one hand-written card. Admitted only with no reason.</summary>
    internal sealed record Assessment(
        string Card, string TypeName, string? File, GeneratedCard? Generated, IReadOnlyList<string> Reasons)
    {
        public bool Admitted => Reasons.Count == 0;
        public bool Generatable => Generated is not null;
    }

    private const string Factories = "Majik.Core/CardData/Factories";
    private const string Data = "Majik.Core/CardData/Cards";
    private const string Golden = "Majik.Core.Tests/CardData/Definitions/golden";

    // The cards replaced so far: ReplacedFactoryCardsAtEverySeatInAGameTests plays each of them.
    internal const string Replaced = "Majik.Core.Api.Tests/Definitions/replaced-factory-cards.txt";
    // Where a run adds its own list, read beside the one above.
    internal const string ReplacedFolder = "Majik.Core.Api.Tests/Definitions/replaced-factory-cards";

    // The lists kept by hand that name a card of an old route.
    private static readonly string[] Lists =
    [
        "Majik.Core/CardData/LandsBuiltByDefinition.cs",
        "Majik.Core/CardData/SpellTemplates/PartialTemplateBinds.List.cs",
        "Majik.Core/CardData/UnsupportedSpells.cs",
        "Majik.Core.Api.Tests/DeckValidation/UnprovenKeywordsGuardTests.cs",
    ];

    [GeneratedRegex(@"^(?:(?:public|internal|file|static|sealed|abstract|partial|readonly|ref)\s+)*(?:class|record\s+struct|record|struct|interface|enum)\s+(\w+)", RegexOptions.Multiline)]
    private static partial Regex TopLevelType();

    [GeneratedRegex(@"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\\n])*""|'(?:\\.|[^'\\\n])')|//[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex CommentOrString();

    [GeneratedRegex(@"[A-Za-z_]\w*|""([a-z0-9-]+)""")]
    private static partial Regex WordOrSlug();

    public static Task<int> RunAsync(string[] args) => Task.FromResult(Run(args, System.Console.Out));

    /// <summary>Every card a factory class of the engine registers, by its compiled <c>[CardName]</c>.</summary>
    internal static IReadOnlyList<HandWrittenCard> HandWritten() =>
        [.. GeneratedCardInventory.HandWrittenTypes
            .Where(t => t.Namespace == "Majik.Core.CardData.Factories")
            .SelectMany(CardsOf)
            .OrderBy(c => c.Card, StringComparer.Ordinal)];

    // An alternate name is no card of its own (CR 201.6). A factory that also registers the card it names is one
    // card, whose definition serves both names.
    private static IEnumerable<HandWrittenCard> CardsOf(Type factory)
    {
        var names = factory.GetCustomAttributes<CardNameAttribute>(false).Select(a => a.Name).ToArray();
        return names.Where(name => !CardNameAliases.HasAlias(name) || !names.Contains(CardNameAliases.Resolve(name)))
            .Select(name => new HandWrittenCard(name, factory.Name, null, factory));
    }

    /// <summary>Each card with every reason it cannot be replaced today; none when it can.</summary>
    /// <param name="claims">The family claims, or null to leave the claims unchecked: many proofs play a card only
    /// once it has a definition, so the claims of a cohort are checked after it is converted
    /// (<c>GeneratedDefinitionGuardTests</c>, check 3).</param>
    internal static IReadOnlyList<Assessment> Assess(
        IReadOnlyList<HandWrittenCard> cards, string root, IReadOnlyCollection<(string Card, int Line, string Citation)>? claims)
    {
        var sources = Sources.Read(root);
        var claimed = claims is null ? null : claims.ToHashSet();
        return WholeFiles([.. cards.Select(card => Assess(card, root, sources, claimed))]);
    }

    private static Assessment Assess(
        HandWrittenCard card, string root, Sources sources, HashSet<(string, int, string)>? claimed)
    {
        var reasons = new List<string>();
        var file = card.File ?? sources.Declaring(card.TypeName);
        if (ImplementedCardNames.InlineFallbackNames.Contains(card.Card))
            reasons.Add("it is an inline fallback name: without the factory it is built with no controller");

        GeneratedCard? generated = null;
        var row = EmbeddedCardRepository.Shared.GetByName(card.Card);
        if (row is null || row.Name != card.Card) reasons.Add("no card of the pool has this name");
        else
        {
            var result = DefinitionGenerator.GenerateReplacing(row, card.Registration ?? typeof(ReplaceFactoriesCommand));
            generated = result.Card;
            reasons.AddRange(result.Refusals);
        }

        if (claimed is not null && generated is not null)
            reasons.AddRange(generated.Lines
                // A Class is read by its sections and no family claims a line.
                .Where(l => l.Citation != ClassSectionSource.Reading && !claimed.Contains((card.Card, l.Line, l.Citation)))
                .Select(l => $"line {l.Line} has no claim for {l.Citation}"));

        if (file is null || !System.IO.File.Exists(file))
            reasons.Add($"the file of {card.TypeName} is not there");
        else
        {
            var text = System.IO.File.ReadAllText(file);
            var own = Sources.Relative(root, file);
            var names = TopLevelType().Matches(text).Select(m => m.Groups[1].Value).Append(card.TypeName)
                .Concat(DataOf(root, text, card.Card).Select(slug => $"\"{slug}\"")).Distinct();
            foreach (var name in names)
                reasons.AddRange(sources.Using(name).Where(path => path != own)
                    .Select(path => Sources.IsTest(path) ? $"{name} is named by a test: {path}" : $"{name} is used in {path}"));
        }

        return new(card.Card, card.TypeName, file, generated, reasons);
    }

    // The card data files a factory's source reads, and the card's own file by name, which a factory may
    // never have read: left behind, it would give the card a second route.
    private static IEnumerable<string> DataOf(string root, string source, string card) =>
        WordOrSlug().Matches(source).Where(m => m.Groups[1].Success).Select(m => m.Groups[1].Value)
            .Append(NotSlug().Replace(card.ToLowerInvariant().Replace("'", ""), "-").Trim('-'))
            .Distinct().Where(slug => System.IO.File.Exists(Path.Combine(root, Data, slug + ".json")));

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotSlug();

    /// <summary>Refuses each card the comparison of the two routes does not name, and each one it found different or
    /// did not play whole, unless a reason is given.</summary>
    /// <param name="compared">The lines <c>RouteComparisonTests</c> writes: "same", "differs" or "not-played", the
    /// card, and what was found.</param>
    internal static IReadOnlyList<Assessment> Compared(
        IReadOnlyList<Assessment> cards, IEnumerable<string> compared, IEnumerable<string> explained)
    {
        var found = compared.Select(line => line.Split('\t')).Where(cells => cells.Length > 1).ToLookup(cells => cells[1]);
        var reasons = explained.Select(line => line.Split('\t'))
            .Where(cells => cells.Length > 1 && cells[1].Trim().Length > 0).Select(cells => cells[0]).ToHashSet(StringComparer.Ordinal);
        return [.. cards.Select(card =>
        {
            var verdicts = found[card.Card].ToList();
            IEnumerable<string> refused = verdicts.Count == 0 ? ["it was not compared on both routes"]
                : reasons.Contains(card.Card) ? []
                : verdicts.Where(v => v[0] != "same").Select(v => $"{v[0]}, with no reason given: {string.Join(' ', v.Skip(2))}");
            return card with { Reasons = [.. card.Reasons, .. refused] };
        })];
    }

    /// <summary>A factory file goes whole or not at all: a refused card keeps the others of its file.</summary>
    private static IReadOnlyList<Assessment> WholeFiles(IReadOnlyList<Assessment> results)
    {
        var refused = results.Where(r => !r.Admitted && r.File is not null).ToLookup(r => r.File!, r => r.Card);
        return [.. results.Select(r => r.Admitted && refused[r.File!].Any()
            ? r with { Reasons = [$"its file also registers {string.Join(", ", refused[r.File!])}, which is refused"] }
            : r)];
    }

    /// <summary>The cohort with every other card its factory files register: deleting a file takes them all.</summary>
    internal static IEnumerable<Assessment> WithTheirFiles(IReadOnlyList<Assessment> cohort, IReadOnlyList<Assessment> all)
    {
        var files = cohort.Select(c => c.File).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return all.Where(a => cohort.Contains(a) || a.File is not null && files.Contains(a.File));
    }

    /// <summary>Replaces the admitted cards; the others are left alone. A factory file's cards change together or
    /// not at all. Returns the names replaced.</summary>
    internal static IReadOnlyList<string> Apply(string root, IReadOnlyList<Assessment> cohort,
        DefinitionForm form = DefinitionOutput.ActiveForm)
    {
        var replacements = cohort.Where(c => c.Admitted).ToArray();
        if (replacements.Length == 0) return [];
        var files = new DefinitionFiles(Path.Combine(root, DefinitionOutput.DirectoryPath), form);
        var inventory = files.Scan();
        files.ValidateTargets(replacements.Select(c => c.Generated!), inventory);
        foreach (var card in replacements)
            if (inventory.TryGetValue(card.Card, out var existing))
                throw new FormatException($"{Path.GetFileName(existing.Path)}: '{card.Card}' already has a generated definition");

        var replaced = new List<string>();
        // Each run adds its cards in a file of its own, named for its first card, so that two slices never edit the same
        // lines (project item 355260242). A card is replaced once, so no two runs name the same file.
        var added = replacements.Select(c => c.Card).Order(StringComparer.Ordinal).FirstOrDefault() is { } first
            ? Path.Combine(root, ReplacedFolder, Regex.Replace(first.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-') + ".txt")
            : null;
        foreach (var unit in replacements.GroupBy(c => c.File!, StringComparer.Ordinal))
        {
            var writes = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
            var source = System.IO.File.ReadAllText(unit.Key);
            foreach (var card in unit)
                writes[files.PathOf(card.Generated!.ClassName)] = files.Write(card.Generated);
            writes[unit.Key] = null;
            foreach (var slug in unit.SelectMany(card => DataOf(root, source, card.Card)).Distinct())
                foreach (var folder in new[] { Data, Golden })
                {
                    var path = Path.Combine(root, folder, slug + ".json");
                    if (System.IO.File.Exists(path)) writes[path] = null;
                }
            foreach (var list in Lists.Select(l => Path.Combine(root, l)).Where(System.IO.File.Exists))
            {
                var bytes = System.IO.File.ReadAllBytes(list);
                var edited = unit.Aggregate(bytes, (current, card) => WithoutRow(current, card.Card));
                if (!edited.AsSpan().SequenceEqual(bytes)) writes[list] = edited;
            }
            if (System.IO.File.Exists(Path.Combine(root, Replaced)))
                writes[added!] = System.Text.Encoding.UTF8.GetBytes(string.Concat(
                    (System.IO.File.Exists(added) ? System.IO.File.ReadAllLines(added) : [])
                    .Where(line => line.Length > 0).Concat(unit.Select(c => c.Card))
                    .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(line => line + "\n")));
            Commit(writes);
            replaced.AddRange(unit.Select(c => c.Card));
        }
        replaced.Sort(StringComparer.Ordinal);
        return replaced;
    }

    // A row of a hand-kept list: the quoted name, or "name|keyword" with its item.
    private static byte[] WithoutRow(byte[] file, string card)
    {
        var bom = file is [0xEF, 0xBB, 0xBF, ..];
        var text = System.Text.Encoding.UTF8.GetString(file, bom ? 3 : 0, file.Length - (bom ? 3 : 0));
        var name = Regex.Escape(card);
        var edited = Regex.Replace(text,
            $@"^[ \t]*(?:@?""{name}""|\[""{name}\|[^""]*""\][ \t]*=[ \t]*""[^""]*""),[^\n]*\n", "", RegexOptions.Multiline);
        if (edited == text) return file;
        var bytes = System.Text.Encoding.UTF8.GetBytes(edited);
        return bom ? [0xEF, 0xBB, 0xBF, .. bytes] : bytes;
    }

    // Writes (bytes) and deletes (null) as one: every file is put back when one of them fails.
    private static void Commit(Dictionary<string, byte[]?> writes)
    {
        var before = writes.Keys.ToDictionary(p => p, p => System.IO.File.Exists(p) ? System.IO.File.ReadAllBytes(p) : null);
        var locked = before.FirstOrDefault(f => f.Value is not null
            && System.IO.File.GetAttributes(f.Key).HasFlag(FileAttributes.ReadOnly)).Key;
        if (locked is not null) throw new IOException($"{locked} is read-only: nothing of its card was changed.");
        var done = new List<string>();
        try
        {
            foreach (var (path, bytes) in writes)
            {
                done.Add(path);
                Put(path, bytes);
            }
        }
        catch (Exception)
        {
            foreach (var path in done) Put(path, before[path]);
            throw;
        }

        static void Put(string path, byte[]? bytes)
        {
            if (bytes is null) System.IO.File.Delete(path);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                System.IO.File.WriteAllBytes(path, bytes);
            }
        }
    }

    internal static int Run(string[] args, TextWriter output)
    {
        string? claimsFile = null, cardsFile = null, family = null, outFile = null, comparedFile = null, explainedFile = null;
        bool report = false, apply = false, all = false;
        var max = int.MaxValue;
        for (var i = 0; i < args.Length; i++)
        {
            string? Value() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i])
            {
                case "--report": report = true; break;
                case "--apply": apply = true; break;
                case "--all-admitted": all = true; break;
                case "--claims" when Value() is { } value: claimsFile = value; break;
                case "--compared" when Value() is { } value: comparedFile = value; break;
                case "--explained" when Value() is { } value: explainedFile = value; break;
                case "--cards" when Value() is { } value: cardsFile = value; break;
                case "--family" when Value() is { } value: family = value; break;
                case "--out" when Value() is { } value: outFile = value; break;
                case "--max" when int.TryParse(Value(), out var value) && value > 0: max = value; break;
                default: return Usage(output, $"unknown or incomplete option '{args[i]}'");
            }
        }

        var cohorts = (cardsFile is not null ? 1 : 0) + (family is not null ? 1 : 0) + (all ? 1 : 0);
        if (report == apply || cohorts > 1 || apply && cohorts != 1)
            return Usage(output, "choose --report, or --apply with one of --cards, --family, --all-admitted");
        if (apply && comparedFile is null)
            return Usage(output, "--apply needs --compared: a card is replaced only after its two builds were compared");

        WholeLineFamily? reader = null;
        if (family is not null)
        {
            reader = NodeFamilyRegistry.Discover(typeof(WholeLineFamily).Assembly).OfType<WholeLineFamily>()
                .SingleOrDefault(f => f.Id == family || f.Name == family);
            if (reader is null) return Usage(output, $"no whole-line family '{family}'");
        }

        var root = DefinitionFiles.RepositoryRoot();
        if (root is null) return Usage(output, "Majik.sln not found above the working folder");

        var claims = claimsFile is null ? null : System.IO.File.ReadAllLines(claimsFile)
            .Select(line => line.Split('\t'))
            .Select(cells => (cells[0], int.Parse(cells[1], System.Globalization.CultureInfo.InvariantCulture), cells[2]))
            .ToList();
        var assessed = Assess(HandWritten(), root, claims);
        var names = cardsFile is null ? null : System.IO.File.ReadAllLines(cardsFile)
            .Select(l => l.Trim()).Where(l => l.Length > 0).ToHashSet(StringComparer.Ordinal);

        using var text = new StringWriter();
        if (apply)
        {
            assessed = WholeFiles(Compared(assessed, System.IO.File.ReadAllLines(comparedFile!),
                    explainedFile is null ? [] : System.IO.File.ReadAllLines(explainedFile)));
            var cohort = assessed
                .Where(a => names?.Contains(a.Card) ?? true)
                .Where(a => reader is null || a.Generated is not null && a.Generated.Lines.Any(line =>
                    EmbeddedCardRepository.Shared.GetByName(a.Card) is { } row
                    && PrintedLines.Of(row).Any(p => p.Number == line.Line && reader.Read(row, p) is not null)))
                .Where(a => a.Admitted || names is not null)
                .Take(max)
                .ToList();
            cohort = [.. WithTheirFiles(cohort, assessed)];
            foreach (var missing in names?.Except(assessed.Select(a => a.Card)) ?? [])
                text.WriteLine($"error: {missing} is no hand-written card");
            foreach (var refusal in cohort.Where(a => !a.Admitted))
                text.WriteLine($"refused\t{refusal.Card}\t{string.Join("; ", refusal.Reasons)}");
            IReadOnlyList<string> replaced;
            try { replaced = Apply(root, cohort); }
            catch (FormatException error)
            {
                output.WriteLine($"error: {error.Message}");
                return 1;
            }
            foreach (var card in replaced) text.WriteLine($"replaced\t{card}");
            text.WriteLine($"replace-factories: {replaced.Count} replaced, {cohort.Count(a => !a.Admitted)} refused.");
        }
        else
        {
            foreach (var card in assessed)
                text.WriteLine($"{(card.Admitted ? "admitted" : "refused")}\t{card.Card}\t{card.TypeName}\t{string.Join("; ", card.Reasons)}");
            var claimedCount = claims is null ? "claims not checked" : assessed.Count(a => a.Generatable
                && !a.Reasons.Any(r => r.Contains("has no claim for", StringComparison.Ordinal))) + " of them claimed";
            text.WriteLine($"replace-factories: {assessed.Count} hand-written, {assessed.Count(a => a.Generatable)} generatable, " +
                $"{claimedCount}, {assessed.Count(a => a.Admitted)} admitted.");
        }

        output.Write(text.ToString());
        if (outFile is not null) System.IO.File.WriteAllText(outFile, text.ToString());
        return 0;
    }

    private static int Usage(TextWriter output, string problem)
    {
        output.WriteLine($"error: {problem}");
        output.WriteLine(HelpText);
        return 2;
    }

    // Which .cs file uses which word, comments left out. Read once for a run.
    private sealed class Sources
    {
        private readonly Dictionary<string, HashSet<string>> _uses = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _declaring = new(StringComparer.Ordinal);

        public static Sources Read(string root)
        {
            var sources = new Sources();
            foreach (var project in Directory.GetDirectories(root, "Majik.*"))
                foreach (var path in Directory.GetFiles(project, "*.cs", SearchOption.AllDirectories))
                {
                    var relative = Relative(root, path);
                    if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal))
                        continue;
                    var code = CommentOrString().Replace(System.IO.File.ReadAllText(path), m => m.Groups[1].Success ? m.Value : " ");
                    foreach (Match word in WordOrSlug().Matches(code))
                    {
                        if (!sources._uses.TryGetValue(word.Value, out var paths)) sources._uses[word.Value] = paths = [];
                        paths.Add(relative);
                    }
                    if (relative.StartsWith(Factories + "/", StringComparison.Ordinal))
                        foreach (Match type in TopLevelType().Matches(code))
                            sources._declaring.TryAdd(type.Groups[1].Value, path);
                }
            return sources;
        }

        public string? Declaring(string type) => _declaring.GetValueOrDefault(type);

        public IEnumerable<string> Using(string word) =>
            _uses.TryGetValue(word, out var paths) ? paths.Order(StringComparer.Ordinal) : [];

        public static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

        public static bool IsTest(string path) =>
            path.Split('/')[0] is var project && (project.Contains("Tests", StringComparison.Ordinal) || project == "Majik.TestSupport");
    }
}

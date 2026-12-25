using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>A repository rewrite. The unit of work is a checkout, since two numbers
/// can trade places. No semantic model is needed, even for the C# sources.</summary>
internal static class Rules2026
{
    internal const string Name = "rules-2026";
    private const string Stamp = "scripts/codemod/rules-2026/applied";
    private static readonly string Data = Path.Combine(AppContext.BaseDirectory, Name);
    private static readonly Dictionary<string, string> Moves =
        new[] { "moves.tsv", "corrections.tsv" }.SelectMany(file => File.ReadLines(Path.Combine(Data, file)))
            .Select(s => s.Split('\t')).ToDictionary(c => c[0], c => c[1], StringComparer.Ordinal);

    private const string Marker = @"(?<![a-zA-Z0-9])(?i:CR|SBA|rules?|§)\s*[:_]? *";
    private const string Number = @"[1-9]\d\d(?:[._]\d+[a-z]{0,2})?(?![a-z0-9]|\.\d)";
    private const string Separator = @"\s*(?:[,;/&+–—-]|\band\b|\bor\b|\bto\b)\s*";
    private static readonly Regex Citation = new(
        $@"(?:(?<marker>{Marker})|(?<![a-zA-Z0-9.#$]))(?<number>{Number})" +
        $@"(?<tail>(?:[-–/][a-z]{{1,2}}|, *[b-z])(?![A-Za-z0-9])|[-–]\d{{1,2}}(?![.0-9]))*",
        RegexOptions.Compiled);
    private static readonly Regex Joined = new($"^{Separator}$", RegexOptions.Compiled);
    private static readonly Regex Clause = new($@";|,(?=\s*{Marker}723\b)", RegexOptions.Compiled);
    // Some call sites predate even the old edition. Judge these against their
    // subject, before consulting the edition table. Never feed a target back in.
    private static string? Resolve(string number, string path, string line)
    {
        bool Has(string word) => line.Contains(word, StringComparison.OrdinalIgnoreCase);
        bool FileHas(string word) => path.Contains(word, StringComparison.OrdinalIgnoreCase);
        if (number.StartsWith("723.", StringComparison.Ordinal) || number == "723")
        {
            if (!Has("ending a turn") && (Has("preparation") || Has("prepared") || FileHas("Preparation")))
                return number;
        }
        bool playerControl = Has("control") || Has("player") || FileHas("Control") ||
            FileHas("Mindslaver") || FileHas("Emrakul") || FileHas("TurnDriver") || FileHas("CardPromptDecision") ||
            FileHas("RemoteAgent") && Has("payer");
        switch (number)
        {
            case "106.1c" when Has("{G}{G}"): return "107.4a";
            case "110.5g" when Has("a copy") || FileHas("Spell.cs") || FileHas("StackResolver"): return "704.5e";
            case "114.1a" when Has("cast (") || Has("normal cast"): return "601.2a";
            case "117.11" when FileHas("SetessanChampion"): return "118.12";
            case "117.7c" when Has("202.1a") || Has("printed mana cost") || Has("via Suspend"): return "118.6";
            case "508.3g" when FileHas("VojaJaws") || Has("whenever this creature attacks") && !Has("attacking"): return "508.3a";
            case "602.6a" when Has("timing") || Has("non-creatures"): return "117.1b";
            case "603.3e" when Has("targets at"): return "603.3d";
            case "605.1c" when FileHas("WitchbaneOrb"): return "109.5";
            case "605.1c" when FileHas("PithingNeedle"): return "614.12a";
            case "701.16e" when FileHas("PhyrexianObliterator"): return "609.3";
            case "701.50b" when !Has("complet") && (Has("connive") || Has("draw") || Has("nonland")): return "701.50d";
            case "702.32d" when Has("when you cycle") || Has("on-cycle") || Has("from the graveyard") ||
                Has("702.32d / CR 603.6"): return "702.29c";
            case "702.32d" when Has("typecycling is") || Has("generic") && Has("marker"): return "702.29f";
            case "702.32d" when Has("tutor") || Has("typed") || Has("cycling ability shape") ||
                Has("Cycling activated ability shape") || Has("Mountaincycling") || Has("Swampcycling") ||
                Has("Forestcycling") || Has("Plainscycling") || Has("landcycling") || Has("typecycling") ||
                FileHas("PaleRecluse") && Has("activated abilities"): return "702.29e";
            // The new 702.49c retains the defender, but no longer covers activation.
            case "702.49c" when Has("legal after combat damage"): return "702.49a";
            case "706.10" when Has("enters-as-copy") || FileHas("PhantasmalBear") || FileHas("ScryfallCardFactory"): return "707.5";
            case "706.10" when FileHas("CoilingRebirth") || FileHas("Glasspool"): return "707.9";
            case "706.10a" when Has("target") && !Has("distinct copy stack object"): return "707.10c";
            case "712.4" when Has("meld") || FileHas("Meld") || FileHas("DefinitionBuild.cs"): return "713.1";
            case "712.4" when Has("split") || FileHas("SplitCardCast"): return "709.3";
            case "712.4" when Has("702.102b"): return "702.102c";
            case "712.4" when Has("front face") && !Has("MDFC"): return "712.11";
            case "712.4" when Has("MDFC") || Has("712.3") || Has("No transform") || FileHas("Pathway") || FileHas("Mdfc"): return "712.6e";
            case "712.4" when Has("back face") || Has("copiable") || Has("only the chosen") || FileHas("Factory") || FileHas("Copy") || FileHas("OracleLoyalty") || FileHas("SpellCastDraw"): return "712.6";
            case "712.4a" when Has("front face") || Has("MDFC") || FileHas("Mdfc"): return "712.6a";
            case "712.4a" when Has("half") || Has("cast") || FileHas("SplitCardCast"): return "709.3";
            case "712.6" when Has("712.3") || Has("305.1"): return "712.9";
            case "712.6" when FileHas("FuseAlternativeCost"): return "709.2";
            case "712.7" when FileHas("SpellCastDraw"): return "712.6e";
            case "712.8d" when Has("modal DFC with its back face up"): return "712.6e";
            case "712.9" when FileHas("LegacyPermanentFaces") || FileHas("MdfcCastFlow"): return "712.9";
            case "712.10" when FileHas("Pathway"): return "712.9";
            case "712.12" when Has("cast option") || Has("which face"): return "712.8b";
            case "714.3a" when Has("702.155") || Has("read ahead"): return "715.3b";
            case "715" when Has("extra-turn"): return "500.7";
            case "715.4" when Has("top card") || Has("top of your library") || Has("peek (") ||
                Has("from-top") || FileHas("LibraryTopPlayPermissions"): return "401.5";
            case "715.4" when Has("resolves into exile") || Has("exiled on an adventure") || FileHas("AdventureState"): return "716.3d";
            case "715.4" when Has("IsNameable") || FileHas("CardNameChoice"): return "716.5";
            // A Class's level bar governs activation. Its sections and the distinction
            // from leveler cards have their own rules.
            case "716.2d" when Has("copiable"): return "717.2b";
            case "716.2d" when Has("becomes level") || FileHas("CaretakersTalentFactory"): return "717.3";
            case "716.3" when Has("sorcery") || Has("716.3, 716.4") || Has("levels up") || Has("leveling up")
                || FileHas("TalentFactory"): return "717.2a";
            case "716.4" when Has("716.2b") && Has("loses"): return "717.2b";
            case "716.4" when !Has("leveler") && (Has("level") || Has("sequential") || Has("716.3") || FileHas("ClassState")): return "717.2a";
            case "718" when Has("Plot") || FileHas("MechanicPrimitive") || FileHas("Slickshot") || FileHas("Spinewoods"): return "702.170";
            case "718" when Has("loop"): return "733";
            case "718.2" when FileHas("Factory"): return "702.170d";
            case "720" when Has("715") || FileHas("Adventure"): return "721";
            case "720" when Has("305.2") || Has("land play") || Has("additional land") || FileHas("LandDropTracker"): return "305.2";
            case "720" when Has("loop"): return "733";
            case "720" when Has("restart"): return "728";
            case "720" when FileHas("SolitarySanctuary") || Has("control change") || Has("live controller"): return "109.5";
            case "720" when Has("control") || FileHas("Control") || FileHas("Mindslaver"): return "724";
            case "720.1" when playerControl && !Has("Omen") && !Has("715.1"): return "724.1";
            case "720.2" when playerControl && !Has("Omen") && !Has("715.2"): return "724.3";
            case "720.3" when Has("720.1") || Has("720.2") || FileHas("Control") || FileHas("Mindslaver"): return "724.5";
            case "720.3c" when Has("Omen shuffled"): return "721.3d";
            case "720.4" when FileHas("ControlPlayerRegistry"): return "724.1a";
            case "720.5" when Has("720.6"): return "724.5";
            case "722" when Has("fuse"): return "702.102";
            case "722.6" when Has("different chooser"): return "724.5";
            case "713" when Has("Meld cards"): return number;
            case "727" when Has("601.2") || Has("cancel"): return "734";
            case "731" when Has("Rewind") || Has("Ordering"): return "734";
            case "731.1" when Has("cast") || Has("rew") || Has("sacrifice") || FileHas("SpellCast") || FileHas("SparkHarvest"): return "734.1";
            case "732" when Has("loop") || Has("shortcut") || FileHas("LoopSafetyNet"): return "733";
            case "732.2" when Has("loop") || Has("for ever") || FileHas("ReturnTriggersAreJudged"): return "733.2";
            case "733.1" when FileHas("ActivationAdversarial"): return "734.1";
        }
        return Moves.GetValueOrDefault(number);
    }

    private static void ReadLine(string path, TextLine source, Lazy<SyntaxNode>? syntax, List<Edit> edits, RunReport report)
    {
        var line = source.ToString();
        var last = -1;
        string? previous = null;
        bool previousChanged = false;
        foreach (Match match in Citation.Matches(line))
        {
            var token = match.Groups["number"];
            var number = token.Value.Replace('_', '.');
            var marked = match.Groups["marker"].Success || last >= 0 && Joined.IsMatch(line[last..token.Index]);
            if (!marked && !IsReference(path, line, token.Index, number, match.Index + match.Length)) continue;
            // An argument beside a trailing comment can look like a parenthesized
            // citation. A comment belongs to a nearby token but lies outside its Span.
            if (syntax != null)
            {
                var position = source.Start + token.Index;
                var code = syntax.Value.FindToken(position);
                if (code.IsKind(SyntaxKind.NumericLiteralToken) && code.Span.Contains(position)) continue;
            }
            var boundary = last;
            last = match.Index + match.Length;
            // A comparison can mention both meanings of 723 on the same line.
            var context = line;
            if (number == "723" || number.StartsWith("723.", StringComparison.Ordinal))
            {
                var left = 0;
                var right = line.Length;
                foreach (Match separator in Clause.Matches(line))
                {
                    if (separator.Index < token.Index) left = separator.Index + 1;
                    else { right = separator.Index; break; }
                }
                context = line[left..right];
            }
            var target = Resolve(number, path, context) ?? number;
            if (target == "removed")
            {
                previous = null;
                report.Sites.Add(new(path, source.LineNumber + 1, SiteOutcome.Skipped, $"removed {number}"));
                continue;
            }
            var replacement = token.Value.Contains('_') ? target.Replace('.', '_') : target;
            var length = token.Length;
            if (number.Contains('.'))
            {
                foreach (Capture suffix in match.Groups["tail"].Captures)
                {
                    var part = suffix.Value.TrimStart('-', '–', '/', ',', ' ');
                    var digits = char.IsDigit(part[0]);
                    var original = digits ? number[..4] + part : Stem(number) + part;
                    var mapped = Resolve(original, path, context) ?? original;
                    if (mapped == "removed")
                    {
                        // A shorthand endpoint is still a citation. Block the whole write.
                        report.Sites.Add(new(path, source.LineNumber + 1, SiteOutcome.Skipped, $"removed {original}"));
                        return;
                    }
                    var prefix = digits && target.Length >= 4 ? target[..4] : Stem(target);
                    replacement += mapped.StartsWith(prefix, StringComparison.Ordinal)
                        ? suffix.Value[..^part.Length] + mapped[prefix.Length..]
                        : ", " + mapped;
                    length += suffix.Length;
                }
            }
            var from = line.Substring(token.Index, length);
            if (from == "712.3–4") replacement = "712.3, 712.6";
            if (from == "702.94b–c") replacement = "702.94";
            if (from == "702.21e/f") replacement = "702.21a";
            // Several obsolete citations and the adjacent current one converge.
            var duplicate = previous == replacement && (previousChanged || from != replacement)
                && (Regex.IsMatch(line[boundary..token.Index], @"^\s*[,/]\s*(?:CR )?$") ||
                    // Collapse the duplicated family metadata, never arbitrary method arguments.
                    line.Contains("base(\"undying\",", StringComparison.Ordinal) && line[boundary..token.Index] == "\", \"CR ");
            previousChanged = from != replacement;
            previous = replacement;
            if (duplicate)
                edits.Add(new(TextSpan.FromBounds(source.Start + boundary, source.Start + token.Index + length), ""));
            else if (previousChanged)
                edits.Add(new(new TextSpan(source.Start + token.Index, length), replacement));
            else continue;
            report.Sites.Add(new(path, source.LineNumber + 1, SiteOutcome.Rewritten, $"{from} -> {replacement}"));
        }
    }

    private static string Stem(string s) => s.TrimEnd("abcdefghijklmnopqrstuvwxyz".ToCharArray());

    // Unmarked continuations, index rows, and data fields. A plain decimal
    // in program text or a price, version, issue, path or statistic isn't a rule.
    private static bool IsReference(string path, string line, int start, string number, int end)
    {
        if (path.EndsWith("rule-owners.tsv", StringComparison.Ordinal) && start == 0) return true;
        var before = line[..start];
        if (path == "RULES_REFERENCE.md" && before.StartsWith("| ", StringComparison.Ordinal)) return true;
        if (path.EndsWith(".json", StringComparison.Ordinal) && before.EndsWith('"') && end < line.Length && line[end] == '"'
            && before.Contains("rule", StringComparison.OrdinalIgnoreCase)) return true;
        if (before.EndsWith("Rule => \"", StringComparison.Ordinal)) return true;
        if (number.Contains('.') && line.Contains("CR ", StringComparison.Ordinal) &&
            (before.EndsWith(", ", StringComparison.Ordinal) || before.EndsWith("value of ", StringComparison.Ordinal))) return true;
        var prefix = before.TrimEnd();
        if (prefix.EndsWith("//", StringComparison.Ordinal)) return true;
        return number.Contains('.') && (prefix.EndsWith('(') || prefix.EndsWith('[') || prefix.EndsWith('\x60'))
            && (line.Contains("//", StringComparison.Ordinal) || path.EndsWith(".md", StringComparison.Ordinal));
    }

    private static string Git(string root, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var git = Process.Start(start)!;
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        if (git.ExitCode != 0) throw new UsageException($"git {arguments[0]} failed");
        return output.TrimEnd('\n', '\r');
    }

    private static Dictionary<string, HashSet<int>> ChangedLines(string root, string mergeBase)
    {
        var lines = new Dictionary<string, HashSet<int>>();
        HashSet<int>? file = null;
        foreach (var line in Git(root, "-c", "core.quotePath=false", "diff", "--no-color", "--no-ext-diff",
                     "--no-textconv", "--unified=0", "--src-prefix=a/", "--dst-prefix=b/", mergeBase, "--").Split('\n'))
        {
            if (line.StartsWith("diff --git ", StringComparison.Ordinal)) file = null;
            if (line.StartsWith("+++ b/", StringComparison.Ordinal) && file == null)
                file = lines[line[6..].TrimEnd('\r', '\t')] = [];
            if (file == null || !line.StartsWith("@@ ", StringComparison.Ordinal)) continue;
            var added = line.Split(' ')[2][1..].Split(',');
            var first = int.Parse(added[0]);
            var count = added.Length == 1 ? 1 : int.Parse(added[1]);
            file.UnionWith(Enumerable.Range(first, count));
        }
        return lines;
    }

    private static bool Included(string path) =>
        !path.StartsWith("docs/archive/", StringComparison.Ordinal) &&
        !path.StartsWith("docs/superpowers/plans/", StringComparison.Ordinal) &&
        !path.StartsWith("docs/decisions/", StringComparison.Ordinal) &&
        !path.StartsWith("scripts/codemod/rules-2026/", StringComparison.Ordinal) &&
        !path.StartsWith("scripts/codemod/fixtures/rules-2026/", StringComparison.Ordinal) &&
        !path.StartsWith("Majik.Core/CardData/Defined/Generated/", StringComparison.Ordinal) &&
        !path.StartsWith("Majik.Core/CardData/Catalog/Facts/", StringComparison.Ordinal) &&
        !path.StartsWith("Majik.Core/CardData/Records/", StringComparison.Ordinal) &&
        !path.Contains("/Snapshots/", StringComparison.Ordinal) && !path.Contains("/golden/", StringComparison.Ordinal) &&
        path is not ("Majik.Core.Api.Tests/RulesMap/RulesMapTests.cs" or "MODERN_COVERAGE.md" or "scripts/codemod/Rewrites/Rules2026.cs" or "Majik.Core.Api.Tests/RulesMap/rule-numbers.txt") &&
        Path.GetExtension(path) is ".cs" or ".md" or ".tsv" or ".json" or ".fixture" or ".txt" or ".py" or ".ps1" or ".sh" or ".mjs";

    internal static RunReport Execute(string root, bool dryRun, bool branch, string? audit = null)
    {
        root = Path.GetFullPath(root);
        var report = new RunReport { Rewrite = Name, DryRun = dryRun };
        var mergeBase = branch ? Git(root, "merge-base", "origin/main", "HEAD") : null;
        var branchName = Git(root, "branch", "--show-current").Replace('/', '-');
        var stamp = !branch && Directory.Exists(Path.Combine(root, "scripts/codemod/rules-2026"))
            ? Path.Combine(root, Stamp)
            : Path.Combine(root, Git(root, "rev-parse", "--git-path", $"{Name}-{branchName}-{(branch ? "branch" : "all")}"));
        if (File.Exists(stamp)) return report;
        var changed = mergeBase == null ? null : ChangedLines(root, mergeBase);
        var encodings = new Dictionary<string, Encoding>();
        foreach (var path in Git(root, "ls-files", "-z").Split('\0').Where(Included))
        {
            var file = Path.Combine(root, path);
            if (changed != null && !changed.ContainsKey(path) || !File.Exists(file)) continue;
            report.FilesScanned++;
            var bytes = File.ReadAllBytes(file);
            var bom = bytes is [0xEF, 0xBB, 0xBF, ..];
            Encoding encoding = new UTF8Encoding(bom, throwOnInvalidBytes: true);
            string text;
            try { text = encoding.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)); }
            catch (DecoderFallbackException)
            {
                // A few legacy sources use single-byte punctuation. The edits
                // themselves are ASCII. Latin1 round-trips every other byte.
                encoding = Encoding.Latin1;
                text = encoding.GetString(bytes);
            }
            if (!text.AsSpan().ContainsAny("123456789")) continue;
            var edits = new List<Edit>();
            var source = SourceText.From(text);
            var syntax = path.EndsWith(".cs", StringComparison.Ordinal)
                ? new Lazy<SyntaxNode>(() => CSharpSyntaxTree.ParseText(source).GetRoot()) : null;
            foreach (var line in source.Lines)
            {
                if (changed != null && !changed[path].Contains(line.LineNumber + 1)) continue;
                if (line.Span.Length < 3 || !text.AsSpan(line.Start, line.Span.Length).ContainsAny("123456789")) continue;
                ReadLine(path, line, syntax, edits, report);
            }
            report.FilesVisited++;
            if (edits.Count == 0) continue;
            encodings[path] = encoding;
            report.Changes.Add(new(path, text, Runner.Apply(text, edits, "\n"), edits.Count, bom));
        }
        if (audit != null)
            File.WriteAllLines(audit, report.Sites.Select(s => $"{s.File}:{s.Line}\t{s.Note}"));
        if (!dryRun && report.Skipped == 0)
        {
            foreach (var change in report.Changes)
                File.WriteAllText(Path.Combine(root, change.File), change.After, encodings[change.File]);
            File.WriteAllText(stamp, "2026-11-06\n");
        }
        return report;
    }

    internal static string? Test(string fixtures, string temp)
    {
        var root = Directory.CreateDirectory(Path.Combine(temp, Name)).FullName;
        Git(root, "init", "-q", "-b", "fixture");
        Git(root, "config", "core.autocrlf", "false");
        Git(root, "config", "core.hooksPath", ".git/no-hooks");
        try { return TestCheckout(fixtures, root); }
        finally
        {
            // Git makes loose objects read-only on Windows. Let the harness
            // remove its own temporary repository in the usual cleanup.
            if (OperatingSystem.IsWindows())
                foreach (var obj in Directory.EnumerateFiles(Path.Combine(root, ".git/objects"), "*", SearchOption.AllDirectories))
                    File.SetAttributes(obj, FileAttributes.Normal);
        }
    }

    private static string? TestCheckout(string fixtures, string root)
    {
        var file = Path.Combine(root, "Case.cs");
        var before = File.ReadAllText(Path.Combine(fixtures, "mixed.before.cs.fixture"));
        var after = File.ReadAllText(Path.Combine(fixtures, "mixed.after.cs.fixture"));
        var skip = File.ReadAllText(Path.Combine(fixtures, "mixed.skips.txt")).Trim();
        foreach (var eol in new[] { "\n", "\r\n" })
        {
            File.WriteAllText(file, before.ReplaceLineEndings(eol), new UTF8Encoding(eol == "\r\n"));
            Git(root, "add", "Case.cs");
            var run = Execute(root, dryRun: true, branch: false);
            if (run.Skipped != 2 || run.Sites.Count(s => s.Note.Contains(skip, StringComparison.Ordinal)) != 2)
                return "missing removed rule";
            if (run.Changes.Single().After != after.ReplaceLineEndings(eol))
                return run.Changes.Single().After;
            if (File.ReadAllText(file) != before.ReplaceLineEndings(eol)) return "wrote on dry run";
        }

        File.WriteAllText(file, "// CR 714\n// CR 715\n", new UTF8Encoding(true));
        Git(root, "add", "Case.cs");
        Git(root, "-c", "user.name=fixture", "-c", "user.email=fixture@example.invalid", "commit", "-q", "--no-gpg-sign", "-sm", "base");
        Git(root, "update-ref", "refs/remotes/origin/main", "HEAD");
        const string removed = "// CR 714\n// CR 614.13a-b\n// CR 715\n";
        File.WriteAllText(file, removed);
        if (Execute(root, false, true).Skipped != 1 || File.ReadAllText(file) != removed)
            return "a removed endpoint must block the entire branch rewrite";
        File.WriteAllText(file, "// CR 714\n// CR 715 changed\n// CR 713 added\n", new UTF8Encoding(true));
        if (Execute(root, false, true).Rewritten != 2 ||
            File.ReadAllText(file) != "// CR 714\n// CR 716 changed\n// CR 714 added\n" ||
            File.ReadAllBytes(file) is not [0xEF, 0xBB, 0xBF, ..] || Execute(root, false, true).Rewritten != 0)
            return "branch mode must change only added lines, once";
        if (Execute(root, false, false).Rewritten != 3 || Execute(root, false, false).Rewritten != 0)
            return "checkout mode must run only once";
        return null;
    }
}

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardText;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #5954 — the shared guards, registries and the catalog writer keep no list of whole-line families: a list there is
/// a file every family pull request has to edit. One family named as an example or looked up by name is fine.
/// The source is read as syntax, so the shape the list is written in does not matter.
/// <para>#6172 — the same holds for <c>docs/reference/</c>: a family's text lives in the doc comments of its reader and
/// proof classes, and the families file of the catalog (<c>tools/catalog.sh</c>) lists them from the code.</para>
/// </summary>
[Trait("Category", "Guard")]
public sealed class FamilyRegistrationGuardTests
{
    [Fact]
    public void EveryTypedGrammarNodeHasOneRendererPerKind()
    {
        // Whole-line readers render their own LineReading values. Typed nodes use Grammar.Session.Render.
        var duplicates = Grammar.Engine.Families.Where(family => family is not WholeLineFamily)
            .GroupBy(family => (family.Kind, family.NodeType))
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key.Kind} {group.Key.NodeType.Name}: {string.Join(", ", group.Select(family => family.Id))}");
        duplicates.Should().BeEmpty();
    }

    [Fact]
    public void SharedGuardsHaveNoHandWrittenReaderLists()
    {
        var tests = Directory.GetParent(SourceFolder())!.FullName;
        var catalog = Path.Combine(tests, "Catalog");
        var shared = Directory.GetFiles(SourceFolder(), "*GuardTests.cs")
            .Concat(Directory.GetFiles(SourceFolder(), "Family*.cs"))
            .Concat(Directory.GetFiles(catalog, "*GuardTests.cs"))
            .Concat(Directory.GetFiles(catalog, "*.cs").Where(p => !p.EndsWith("Tests.cs", StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal).ToArray();
        var names = FamilyRegistry.LineFamilies.SelectMany(f => f.CitationNames.Append(f.Id).Append(f.Name))
            .ToHashSet(StringComparer.Ordinal);
        var types = FamilyRegistry.LineFamilies.Select(f => f.GetType().Name).ToHashSet(StringComparer.Ordinal);
        // The engine's constants that spell a name: CyclingFamily.FamilyName, KeywordActionFamilies.Amass.
        var constants = typeof(WholeLineFamily).Assembly.GetTypes()
            .Where(t => t.Name.EndsWith("Family", StringComparison.Ordinal) || t.Name.EndsWith("Families", StringComparison.Ordinal))
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(c => c.IsLiteral && c.GetRawConstantValue() is string value && names.Contains(value))
                .Select(c => $"{t.Name}.{c.Name}"))
            .ToHashSet(StringComparer.Ordinal);
        constants.Should().Contain("KeywordActionFamilies.Amass");

        shared.Select(Path.GetFileName).Should().Contain(["ReaderGuardTests.cs", "FamilyRegistry.cs", "AbilityCatalog.cs"]);
        shared.SelectMany(path => Listed(File.ReadAllText(path), names, types, constants)
                .Select(found => $"{Path.GetFileName(path)}({found.Line}): {found.Text}"))
            .Should().BeEmpty("a reader registers in its own file and a game class declares the families it plays");
    }

    [Fact]
    public void TheReferenceDocumentsHaveNoFamilyEntries()
    {
        var folder = Path.Combine(Directory.GetParent(SourceFolder())!.Parent!.FullName, "docs", "reference");
        File.Exists(Path.Combine(folder, "proofs.md")).Should().BeTrue();
        File.Exists(Path.Combine(folder, "card-data.md")).Should().BeTrue();
        var names = FamilyRegistry.LineFamilies.SelectMany(f => f.CitationNames.Append(f.Id).Append(f.Name))
            .ToHashSet(StringComparer.Ordinal);
        var offenders = DocumentEntries(folder, names).ToArray();
        Assert.True(offenders.Length == 0,
            "Move each family's text into the doc comments of its reader and proof classes (see docs/reference/proofs.md).\n" +
            string.Join('\n', offenders));
    }

    [Theory]
    [InlineData("`sample` (#1) reads a line.")]
    [InlineData("The `sample` family reads a line.")]
    [InlineData("The `sample` family's games play it.")]
    [InlineData("- `sample` (#1) reads a line.")]
    [InlineData("  * `sample` (#1) reads a line.")]
    [InlineData("3. `sample` (#1) reads a line.")]
    [InlineData("## `sample` (#1)")]
    [InlineData("###### line.sample")]
    [InlineData("> `sample` (#1) reads a line.")]
    [InlineData("| `sample` | reads a line |")]
    [InlineData("| family:sample | reads a line |")]
    [InlineData("| [sample](x.md) | reads a line |")]
    [InlineData("**`sample`** (#1) reads a line.")]
    [InlineData("- **The `sample` family** reads a line.")]
    [InlineData("- **A temporary grant (#1).** The `line.sample` family reads a line.")]
    [InlineData("- **A temporary grant (#1).** The `line.old-name` family reads a line.")]
    [InlineData("[`sample`](x.md) (#1) reads a line.")]
    [InlineData("[`old-name`](x.md) (#1) reads a line.")]
    [InlineData("**`old-name`** (#1) reads a line.")]
    [InlineData("`family:sample` (#1) reads a line.")]
    [InlineData("`line.sample` (#1) reads a line.")]
    [InlineData("`family:sample(1)` reads a line.")]
    [InlineData("`old-name` (#1) reads a line.")]
    [InlineData("The `old-name` family reads a line.")]
    [InlineData("The `old-name`'s games play it.")]
    [InlineData("```\nfence\n```\n`sample` (#1) reads a line.")]
    public void TheDocumentGuardRefusesAnEntry(string markdown) =>
        Entries(markdown.Split('\n'), Sample).Should().ContainSingle();

    [Theory]
    [InlineData("A line that names the `sample` family later is an example.")]
    [InlineData("Like `sample` (#1) in a sentence.")]
    [InlineData("See [`sample`](x.md) for a worked example.")]
    [InlineData("[`sample`](x.md).")]
    [InlineData("```\n`sample` (#1) reads a line.\n```")]
    [InlineData("```csharp\nThe `sample` family reads a line.\n```")]
    [InlineData("| `records` | a table row that opens with another code span |")]
    [InlineData("- `Majik.Core/CardText/` (#1) is a path.")]
    [InlineData("`WholeLineFamily` is a type, and `ReadLine` a method.")]
    [InlineData("The `count-by-hand` rule has no family word after it.")]
    [InlineData("<a id=\"x\"></a>**Each family writes its own abilities (#6076).**")]
    public void TheDocumentGuardLetsAFamilyBeNamedLater(string markdown) =>
        Entries(markdown.Split('\n'), Sample).Should().BeEmpty();

    [Fact]
    public void TheDocumentGuardRefusesAFamilyByAnyNameItCitesUnder()
    {
        var names = FamilyRegistry.LineFamilies.SelectMany(f => f.CitationNames.Append(f.Id).Append(f.Name))
            .ToHashSet(StringComparer.Ordinal);
        var cited = FamilyRegistry.LineFamilies.SelectMany(f => f.CitationNames.Where(n => n != f.Name)).ToArray();
        cited.Should().NotBeEmpty("the predefined tokens cite under their own names");
        foreach (var name in cited)
            Entries([$"- `{name}` (#1) reads a line."], names).Select(e => e.Name).Should().Equal(name);
    }

    [Fact]
    public void TheDocumentGuardScansTheWholeFolder()
    {
        // An entry in a document that does not exist yet is found too: the folder is scanned, never a list of files.
        var folder = Directory.CreateTempSubdirectory("reference-docs");
        try
        {
            var subfolder = folder.CreateSubdirectory("nested");
            File.WriteAllText(Path.Combine(subfolder.FullName, "new-topic.md"), "# Topic\n\nThe `sample-new` family reads it.\n");
            DocumentEntries(folder.FullName, Sample).Should().Equal("docs/reference/nested/new-topic.md(3): sample-new");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static readonly HashSet<string> Sample = new(["sample", "line.sample"], StringComparer.Ordinal);

    private static IEnumerable<string> DocumentEntries(string folder, IReadOnlySet<string> names) =>
        Directory.EnumerateFiles(folder, "*.md", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .SelectMany(path => Entries(File.ReadAllLines(path), names).Select(found =>
                $"docs/reference/{Path.GetRelativePath(folder, path).Replace('\\', '/')}({found.Line}): {found.Name}"));

    // A code span can open the line or follow a bold entry label and leading "The".
    private static readonly Regex EntryStart = new(
        @"^\s*(?:(?:>|[-*+]|\d+[.)])\s*)*(?<structural>#{1,6}|\|)?\s*(?:(?:\*\*[^*`]+\*\*|__[^_`]+__)\s+)?(?:\*\*|__)?\[?(?:[Tt]he\s+)?(?:\*\*|__)?\[?`(?<name>[^`]+)`(?<rest>.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex HeadingOrFirstCell = new(
        @"^\s*(?:>\s*)*(?:#{1,6}\s+|\|\s*)(?:\*\*|__)?\[?(?<name>[a-z][a-z0-9:.()\-]*)(?:\]\([^)]*\))?(?:\*\*|__)?\s*(?:\||\(#|#*\s*$)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex EntryShaped = new(
        @"^(?:\*\*|__)?(?:\]\([^)]*\))?(?:\*\*|__)?(?:\s*\(#|\s+family\b|'s\b)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LinkOnly = new(@"^\]\([^)]*\)(?:\*\*|__)?[.\s]*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Hyphenated = new(@"^[a-z][a-z0-9]*(?:-[a-z0-9]+)+$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Each line of a document (fenced code skipped) that is an entry for a family: it opens with a code span that is a
    /// registered name (as <c>family:name</c>, <c>line.name</c> or by a citation name), or a lower-case hyphenated name that
    /// reads as an entry (<c>(#</c>, <c>family</c> or <c>'s</c> follows), which also finds a family renamed or not yet
    /// registered. Headings and the first cell of a table can also use a bare registered name. A prose mention or a
    /// standalone link is allowed.
    /// </summary>
    private static IEnumerable<(int Line, string Name)> Entries(IReadOnlyList<string> lines, IReadOnlySet<string> names)
    {
        var fenced = false;
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                fenced = !fenced;
                continue;
            }
            if (fenced) continue;
            var start = EntryStart.Match(lines[i]);
            if (!start.Success) start = HeadingOrFirstCell.Match(lines[i]);
            if (!start.Success) continue;
            var name = start.Groups["name"].Value;
            var bare = name.StartsWith("family:", StringComparison.Ordinal) ? name["family:".Length..] : name;
            bare = bare.Split('(')[0];
            var rest = start.Groups["rest"].Value;
            if (!start.Groups["structural"].Success && LinkOnly.IsMatch(rest)) continue;
            var slug = bare.StartsWith("line.", StringComparison.Ordinal) ? bare["line.".Length..] : bare;
            if (names.Contains(bare) || names.Contains(slug) || (Hyphenated.IsMatch(slug) && EntryShaped.IsMatch(rest)))
                yield return (i + 1, bare);
        }
    }

    [Theory]
    [InlineData("""IReadOnlyList<string> inventory = ["sample"];""")]
    [InlineData("""static readonly string[] Exempt = { "sample" };""")]
    [InlineData("""IReadOnlyList<string> Inventory() { return ["sample"]; }""")]
    [InlineData("""IEnumerable<string> Inventory() { yield return "sample"; }""")]
    [InlineData("""IReadOnlyList<WholeLineFamily> inventory = [.. new[] { "sample" }.Select(FamilyRegistry.LineFamily)];""")]
    [InlineData("""var inventory = new[] { FamilyRegistry.LineFamily("sample") };""")]
    [InlineData("""var exceptions = new[] { "line.sample" };""")]
    [InlineData("""var exceptions = new HashSet<string>(StringComparer.Ordinal) { "line.sample" };""")]
    [InlineData("""var why = new Dictionary<string, string> { ["sample"] = "#1" };""")]
    [InlineData("""var why = new Dictionary<string, string> { { "sample", "#1" } };""")]
    [InlineData("""var why = new[] { ("sample", "#1") };""")]
    [InlineData("""Check(families, "sample", "line.sample");""")]
    [InlineData("""Check(families, ["sample"]);""")]
    [InlineData("""var rest = families.Where(f => f.Name != "sample");""")]
    [InlineData("""var some = families.Where(f => f.Name == "sample" || f.Name == "line.sample");""")]
    [InlineData("""var some = families.Where(f => f.Name is "sample" or "other");""")]
    [InlineData("""var rest = families.Where(f => f.Name is not "sample");""")]
    [InlineData("""var why = family.Name switch { "sample" => "#1", _ => null };""")]
    [InlineData("""switch (family.Name) { case "sample": return; }""")]
    [InlineData("""var readers = new[] { typeof(SampleFamily) };""")]
    [InlineData("""var names = new[] { SampleFamily.FamilyName };""")]
    [InlineData("""using F = A.SampleFamilies; class C { string[] Exempt = [F.Sample]; }""")]
    [InlineData("""readers.Select(f => f.Name).Should().NotContain(["sample"]);""")]
    public void TheSourceGuardRefusesAList(string source) =>
        Listed(source, ["sample", "line.sample"], ["SampleFamily"], Constants).Should().NotBeEmpty();

    [Theory]
    [InlineData("""[PlaysFamily("sample", "line.sample")] public class MyGame;""")]
    [InlineData("""class C { [InlineData("sample", "line.sample")] public void Here(string a, string b) {} }""")]
    [InlineData("""var reader = FamilyRegistry.LineFamily("sample");""")]
    [InlineData("""var reader = families.First(f => f.Name == "sample");""")]
    [InlineData("""Check([hit, hit with { Family = FamilyRegistry.LineFamily("sample") }]);""")]
    [InlineData("""var reading = new LineReading("sample", "sample");""")]
    [InlineData("""var readers = FamilyRegistry.LineFamilies;""")]
    [InlineData("""var other = new[] { "another word" };""")]
    [InlineData("""var other = new[] { SampleFamily.Heading };""")]
    public void TheSourceGuardLetsOneExampleBeNamed(string source) =>
        Listed(source, ["sample", "line.sample"], ["SampleFamily"], Constants).Should().BeEmpty();

    private static readonly string[] Constants = ["SampleFamily.FamilyName", "SampleFamilies.Sample"];

    /// <summary>Each place <paramref name="source"/> names a family as a member of a list or as an exemption.</summary>
    private static IEnumerable<(int Line, string Text)> Listed(
        string source, IReadOnlyCollection<string> names, IReadOnlyCollection<string> types,
        IReadOnlyCollection<string> constants)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        var aliases = root.DescendantNodes().OfType<UsingDirectiveSyntax>().Where(u => u.Alias is not null)
            .ToDictionary(u => u.Alias!.Name.Identifier.Text, u => Last(u.NamespaceOrType), StringComparer.Ordinal);
        foreach (var node in root.DescendantNodes().OfType<ExpressionSyntax>())
        {
            var naming = node switch
            {
                LiteralExpressionSyntax { RawKind: (int)SyntaxKind.StringLiteralExpression } l => names.Contains(l.Token.ValueText),
                TypeOfExpressionSyntax t => types.Contains(Last(t.Type)),
                MemberAccessExpressionSyntax m => constants.Contains(
                    $"{aliases.GetValueOrDefault(Last(m.Expression), Last(m.Expression))}.{m.Name.Identifier.Text}"),
                _ => false,
            };
            if (!naming || node.Ancestors().Any(a => a is AttributeSyntax) || !InAList(node, names, types)) continue;
            yield return (node.GetLocation().GetLineSpan().StartLinePosition.Line + 1, node.ToString());
        }
    }

    private static bool InAList(ExpressionSyntax entry, IReadOnlyCollection<string> names, IReadOnlyCollection<string> types)
    {
        SyntaxNode node = entry;
        // An entry may be wrapped: a tuple, parentheses, or looked up by LineFamily("name").
        while (true)
        {
            if (node.Parent is ParenthesizedExpressionSyntax or CastExpressionSyntax) node = node.Parent;
            else if (node.Parent is ArgumentSyntax { Parent: TupleExpressionSyntax tuple }) node = tuple;
            else if (node.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call } }
                     && Last(call.Expression) == "LineFamily") node = call;
            else break;
        }
        return node.Parent switch
        {
            ExpressionElementSyntax or InitializerExpressionSyntax or YieldStatementSyntax or CaseSwitchLabelSyntax => true,
            // new Dictionary<..> { ["name"] = .. }
            ArgumentSyntax { Parent: BracketedArgumentListSyntax { Parent: ImplicitElementAccessSyntax } } => true,
            // Two or more names given to one call.
            ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax } list } =>
                list.Arguments.Count(a => a.Expression is LiteralExpressionSyntax l && names.Contains(l.Token.ValueText)) > 1,
            ConstantPatternSyntax pattern => pattern.Parent is BinaryPatternSyntax or UnaryPatternSyntax
                or SwitchExpressionArmSyntax,
            BinaryExpressionSyntax b when b.IsKind(SyntaxKind.NotEqualsExpression) => true,
            BinaryExpressionSyntax b when b.IsKind(SyntaxKind.EqualsExpression) =>
                b.Parent?.IsKind(SyntaxKind.LogicalOrExpression) == true,
            _ => false,
        };
    }

    private static string Last(SyntaxNode name) => name.ToString().Split('.')[^1];

    private static string SourceFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}

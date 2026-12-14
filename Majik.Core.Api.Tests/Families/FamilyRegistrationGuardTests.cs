using System.Reflection;
using System.Runtime.CompilerServices;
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
/// </summary>
[Trait("Category", "Guard")]
public sealed class FamilyRegistrationGuardTests
{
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

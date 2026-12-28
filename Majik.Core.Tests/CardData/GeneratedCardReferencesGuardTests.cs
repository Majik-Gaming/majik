using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class GeneratedCardReferencesGuardTests
{
    private const string GeneratedFolder = "Majik.Core/CardData/Defined/Generated/";
    private const string TargetNamespace = "Majik.Core.CardData.Defined." + "Generated";
    private const string ExceptionsFile = "Majik.Core.Tests/CardData/generated-card-references.tsv";
    private static readonly string[] Projects =
    [
        "Majik.Core", "Majik.Core.Api", "Majik.Bot", "Majik.Console", "Majik.Server", "Majik.TestSupport",
        "Majik.Core.Analyzers", "Majik.Core.SourceGen", "Majik.Bot.Probes",
        "Majik.Core.Tests", "Majik.Core.Api.Tests", "Majik.Bot.Tests", "Majik.Bot.Tests.Integration", "Majik.Server.Tests",
    ];

    [Fact]
    public void CallersUsePrintedNamesInsteadOfGeneratedTypes()
    {
        var working = Ratchet.Working;
        var exceptions = ReadExceptions(ExceptionList.Rows(ExceptionsFile, columns: 4, keyColumns: 2));
        var errors = new List<string>();
        if (Ratchet.Base?.Read(ExceptionsFile) is { } baseline)
        {
            var previous = ReadExceptions(Ratchet.Rows(baseline));
            foreach (var (key, count) in exceptions)
                if (count > previous.GetValueOrDefault(key))
                    errors.Add($"{key}: an exception may only shrink.");
        }

        var seen = new Dictionary<(string Path, string Reference), int>();
        var core = MetadataReference.CreateFromFile(typeof(CardDefinition).Assembly.Location);
        foreach (var project in Projects)
        {
            var trees = working.Sources([project], ".cs")
                .Where(file => !file.Path.StartsWith(GeneratedFolder, StringComparison.Ordinal))
                .Select(file => CSharpSyntaxTree.ParseText(file.Text, new CSharpParseOptions(documentationMode: DocumentationMode.Diagnose), file.Path))
                .ToArray();
            var compilation = CSharpCompilation.Create(project, trees, [core]);
            // A project-wide using leaves no trace in the source files that need it.
            foreach (var (path, text) in working.Sources([project], ".csproj"))
                if (text.Contains(TargetNamespace, StringComparison.Ordinal))
                    errors.Add($"{path}: a project-wide using of the generated namespace.");

            foreach (var tree in trees)
            {
                var root = tree.GetRoot();
                SemanticModel? model = null;
                foreach (var token in root.DescendantTokens(descendIntoTrivia: true))
                {
                    var reference = token.ValueText switch
                    {
                        "GeneratedNamespace" when token.IsKind(SyntaxKind.IdentifierToken) => token.ValueText,
                        "Generated" when token.Parent is SimpleNameSyntax name
                            && IsGeneratedNamespace(name, model ??= compilation.GetSemanticModel(tree)) => "namespace",
                        var value when !token.IsKind(SyntaxKind.XmlTextLiteralToken)
                            && value.Contains(TargetNamespace, StringComparison.Ordinal) => "namespace literal",
                        "Definition" when IsPropertyLookup(token) => "Definition reflection",
                        nameof(CardNameAttribute) or "CardName" when IsReadOverEveryType(token) => "CardName reflection",
                        _ => null,
                    };
                    if (reference is null) continue;
                    var key = (tree.FilePath, reference);
                    // The compiled adapter and the independent test witness are the two intentional readers.
                    if (key is ("Majik.Core/CardData/GeneratedCardInventory.cs", "GeneratedNamespace" or "CardName reflection")
                        or ("Majik.Core.Tests/CardData/CompiledDefinitionDump.cs", "namespace literal" or "Definition reflection"))
                        continue;
                    var count = seen[key] = seen.GetValueOrDefault(key) + 1;
                    if (count > exceptions.GetValueOrDefault(key))
                        errors.Add($"{tree.FilePath}:{token.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {reference}");
                }
            }
        }

        foreach (var (key, count) in exceptions)
            if (count > seen.GetValueOrDefault(key))
                errors.Add($"{key}: remove the unused exception.");

        Assert.True(errors.Count == 0,
            "Use the printed card name with RequiredCard.Definition or RequiredCard.Build<T> (tests), "
            + "or NamedCardFactory.RequireDefinition or BuildRequired<T> (engine). "
            + "To go through every definition, use NamedCardFactory.GeneratedDefinitionNames; every generated card, "
            + "GeneratedCardInventory.Entries; every hand-written factory, GeneratedCardInventory.HandWrittenTypes.\n" + string.Join("\n", errors));
    }

    // GetProperty("Definition") over the engine's types finds generated cards without naming one, and finds fewer
    // of them, silently, once a card is no longer a class.
    private static bool IsPropertyLookup(SyntaxToken token) =>
        token.IsKind(SyntaxKind.StringLiteralToken)
        && token.Parent?.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax call }
        && call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "GetProperty" };

    // A statement or member that lists an assembly's types and reads their card names. It loses the generated
    // cards the same way.
    private static bool IsReadOverEveryType(SyntaxToken token) =>
        token.Parent is SimpleNameSyntax
        && token.Parent.Ancestors().FirstOrDefault(node => node is MemberDeclarationSyntax
            || node is StatementSyntax and not BlockSyntax && node.Ancestors().OfType<StatementSyntax>().All(outer => outer is BlockSyntax)) is { } whole
        && whole.DescendantTokens().Any(other => other.IsKind(SyntaxKind.IdentifierToken)
            && other.ValueText is "GetTypes" or "GetExportedTypes" or "DefinedTypes" or "ExportedTypes");

    private static bool IsGeneratedNamespace(SimpleNameSyntax name, SemanticModel model)
    {
        var qualified = name.Parent switch
        {
            QualifiedNameSyntax parent when parent.Right == name => parent,
            MemberAccessExpressionSyntax parent when parent.Name == name => (SyntaxNode)parent,
            AliasQualifiedNameSyntax parent when parent.Name == name => parent,
            _ => name,
        };
        var symbol = qualified.Parent is BaseNamespaceDeclarationSyntax declaration
            ? model.GetDeclaredSymbol(declaration)
            : model.GetSymbolInfo(qualified).Symbol;
        return symbol is INamespaceSymbol ns && ns.ToDisplayString() == TargetNamespace;
    }

    private static Dictionary<(string Path, string Reference), int> ReadExceptions(IEnumerable<string[]> rows) =>
        rows.ToDictionary(row => (row[0], row[1]), row => ExceptionList.Number(row[3]));
}

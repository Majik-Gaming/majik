using System.Text.Json;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed partial class LegacyCardRouteGuardTests
{
    private const string Core = "Majik.Core";
    private const string CardData = Core + "/CardData";
    private const string Factories = CardData + "/Factories";
    private const string Defined = CardData + "/Defined";
    private const string Cards = CardData + "/Cards";
    private const string Records = CardData + "/Records";
    private const string ImplementedNames = CardData + "/ImplementedCardNames.cs";
    private const string NamedFactory = CardData + "/NamedCardFactory.cs";
    private const string SagaBodies = CardData + "/SagaBinder.LegacyBodies.cs";
    private const string PartialList = CardData + "/SpellTemplates/PartialTemplateBinds.List.cs";
    private const string KeptTemplates = CardData + "/SpellTemplates/PartialTemplateBinds.cs";
    private const string UnchargedCosts = CardData + "/SpellTemplates/UnchargedAdditionalCosts.cs";

    // Refusals, other names for a card, and the lists that are compared as routes of their own.
    private static readonly HashSet<string> NamesWithoutARoute = new(StringComparer.Ordinal)
    {
        CardData + "/UnimplementedCards.cs", CardData + "/UnsupportedSpells.cs", CardData + "/KnownPartialImplementations.cs",
        CardData + "/CardNameAliases.cs", SagaBodies, PartialList, KeptTemplates, UnchargedCosts,
    };

    private static readonly Lazy<(HashSet<string> Exact, HashSet<string> AnyCase)> PoolNames = new(() =>
    {
        var names = Pool.SelectMany(row => row.Faces.Select(face => face.Name).Append(row.Name)).ToHashSet(StringComparer.Ordinal);
        // One word in lower case ("lead", "index") is a word. Several are a name in any case.
        return (names, names.Where(name => name.Contains(' ', StringComparison.Ordinal)).ToHashSet(StringComparer.OrdinalIgnoreCase));
    });

    private static IEnumerable<CardEntity> Pool => EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);

    private static HashSet<Entry> SourceRoutes(Ratchet.ITree tree)
    {
        var result = new HashSet<Entry>();
        // Check the folder before archiving: Git rejects pathspecs with no match, and these folders can disappear.
        if (HasSources(tree, Cards, ".json"))
        {
            foreach (var (_, text) in tree.Sources([Cards], ".json"))
            {
                using var card = JsonDocument.Parse(text);
                if (card.RootElement.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } value)
                    result.Add(new(Json, value));
            }
        }

        AddNames(result, Inline, ListNames(Root(tree.Read(ImplementedNames)), "InlineFallbackNames"));
        AddNames(result, Inline, NameCases(Root(tree.Read(NamedFactory))));
        foreach (var (path, text) in tree.Sources([Core], ".cs"))
        {
            var defined = path.StartsWith(Defined + "/", StringComparison.Ordinal);
            if (!defined && !path.StartsWith(Factories + "/", StringComparison.Ordinal))
            {
                if (!NamesWithoutARoute.Contains(path)) AddNames(result, NamedCode, CardNamesIn(text));
            }
            else if (text.Contains("CardName", StringComparison.Ordinal))
                AddNames(result, defined ? CompiledDefinition : Factory, RegisteredNames(Root(text), path));
        }

        AddNames(result, Saga, MapNames(Root(tree.Read(SagaBodies)), "LegacyBodies"));
        var partials = Root(tree.Read(PartialList));
        AddNames(result, Partial, ListNames(partials, "Unimplemented"));
        AddNames(result, ImplementedPartial, MapNames(partials, "Implemented"));
        AddNames(result, DeckPartial, MapNames(partials, "BuiltInDeck"));
        AddNames(result, KeptTemplate, ListNames(Root(tree.Read(KeptTemplates)), "KeepTemplate"));
        AddNames(result, UnchargedCost, MapNames(Root(tree.Read(UnchargedCosts)), "List"));

        var compiled = result.Where(e => e.Route is Factory or CompiledDefinition).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        AddNames(result, JsonOnly, result.Where(e => e.Route == Json && !compiled.Contains(e.Name)).Select(e => e.Name).ToArray());
        return result;
    }

    /// <summary>Every card name written in the code, however it is used: compared, listed, or kept in a constant.</summary>
    private static IEnumerable<string> CardNamesIn(string text) =>
        SyntaxFactory.ParseTokens(text).Where(token => token.IsKind(SyntaxKind.StringLiteralToken)).Select(token => token.ValueText)
            .Where(words => PoolNames.Value.Exact.Contains(words) || PoolNames.Value.AnyCase.Contains(words));

    /// <summary>Whether the words are more than one card's name: a keyword or another phrase that other cards print ("Level up").</summary>
    private static bool OtherCardsPrint(string words) =>
        Pool.Where(row => !row.Name.Contains(words, StringComparison.OrdinalIgnoreCase))
            .SelectMany(row => row.Faces.SelectMany(face => new[] { face.TypeLine, face.OracleText }).Append(row.TypeLine).Append(row.OracleText))
            .Any(text => text?.Contains(words, StringComparison.Ordinal) == true
                && Regex.IsMatch(text, $@"(?<!\bnamed |\bPartner with |\w){Regex.Escape(words)}(?!\w)", RegexOptions.CultureInvariant));

    private static bool HasSources(Ratchet.ITree tree, string folder, string extension) =>
        tree.Files(folder).Any(path => path.EndsWith(extension, StringComparison.Ordinal));

    private static SyntaxNode Root(string? text) => CSharpSyntaxTree.ParseText(text ?? "").GetRoot();

    private static IEnumerable<string> RegisteredNames(SyntaxNode source, string path)
    {
        foreach (var type in source.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            foreach (var attribute in type.AttributeLists.SelectMany(list => list.Attributes))
            {
                if (attribute.Name.GetLastToken().ValueText is not ("CardName" or "CardNameAttribute")) continue;
                var argument = attribute.ArgumentList?.Arguments
                    .FirstOrDefault(arg => arg.NameColon?.Name.Identifier.ValueText == "name")
                    ?? attribute.ArgumentList?.Arguments.FirstOrDefault();
                if (argument is null || ConstantText(argument.Expression, type) is not { } name)
                    throw new InvalidDataException($"Cannot read the first CardName argument in {path}. Use a literal or a constant in the same class.");
                yield return name;
            }
        }
    }

    private static string? ConstantText(ExpressionSyntax expression, ClassDeclarationSyntax type, int depth = 0)
    {
        if (Text(expression) is { } literal) return literal;
        if (depth >= 16) return null;
        if (expression is ParenthesizedExpressionSyntax parens)
            return ConstantText(parens.Expression, type, depth + 1);
        if (expression is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.AddExpression))
            return ConstantText(binary.Left, type, depth + 1) is { } left
                && ConstantText(binary.Right, type, depth + 1) is { } right ? left + right : null;

        var key = expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax container } member
                when container.Identifier.ValueText == type.Identifier.ValueText => member.Name.Identifier.ValueText,
            _ => null,
        };
        var constant = type.Members.OfType<FieldDeclarationSyntax>()
            .Where(field => field.Modifiers.Any(SyntaxKind.ConstKeyword))
            .SelectMany(field => field.Declaration.Variables)
            .FirstOrDefault(variable => variable.Identifier.ValueText == key)?.Initializer?.Value;
        return constant is null ? null : ConstantText(constant, type, depth + 1);
    }

    private static SyntaxNode? Initializer(SyntaxNode source, string field) => source.DescendantNodes()
        .OfType<VariableDeclaratorSyntax>().FirstOrDefault(node => node.Identifier.ValueText == field)?.Initializer?.Value;

    private static IEnumerable<string> ListNames(SyntaxNode source, string field) =>
        (Initializer(source, field)?.DescendantNodes().OfType<LiteralExpressionSyntax>() ?? [])
        .Select(Text).OfType<string>();

    private static IEnumerable<string> MapNames(SyntaxNode source, string field) =>
        (Initializer(source, field)?.DescendantNodes().OfType<ImplicitElementAccessSyntax>() ?? [])
        .Select(key => key.ArgumentList.Arguments is [var argument] ? Text(argument.Expression) : null).OfType<string>();

    private static IEnumerable<string> NameCases(SyntaxNode source) =>
        source.DescendantNodes().SelectMany(node => node switch
        {
            SwitchExpressionSyntax expression when IsName(expression.GoverningExpression) =>
                expression.Arms.SelectMany(arm => PatternNames(arm.Pattern)),
            SwitchStatementSyntax statement when IsName(statement.Expression) =>
                statement.Sections.SelectMany(section => section.Labels).SelectMany(label => label switch
                {
                    CaseSwitchLabelSyntax @case when Text(@case.Value) is { } name => [name],
                    CasePatternSwitchLabelSyntax pattern => PatternNames(pattern.Pattern),
                    _ => Array.Empty<string>(),
                }),
            IsPatternExpressionSyntax test when IsName(test.Expression) => PatternNames(test.Pattern),
            BinaryExpressionSyntax equality when equality.IsKind(SyntaxKind.EqualsExpression) =>
                IsName(equality.Left) && Text(equality.Right) is { } right ? [right]
                : IsName(equality.Right) && Text(equality.Left) is { } left ? [left] : [],
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax call, ArgumentList.Arguments: [var argument, ..] }
                when call.Name.Identifier.ValueText == "Equals" && IsName(call.Expression)
                    && Text(argument.Expression) is { } compared => [compared],
            _ => Array.Empty<string>(),
        });

    private static bool IsName(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax identifier && identifier.Identifier.ValueText == "name";

    private static IEnumerable<string> PatternNames(PatternSyntax pattern) =>
        pattern.DescendantNodesAndSelf().OfType<ConstantPatternSyntax>().Select(part => Text(part.Expression)).OfType<string>();

    private static string? Text(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
            ? literal.Token.ValueText : null;
}

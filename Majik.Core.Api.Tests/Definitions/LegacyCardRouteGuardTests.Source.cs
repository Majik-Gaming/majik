using System.Text.Json;
using Majik.TestSupport;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed partial class LegacyCardRouteGuardTests
{
    private const string CardData = "Majik.Core/CardData";
    private const string Factories = CardData + "/Factories";
    private const string Defined = CardData + "/Defined";
    private const string Cards = CardData + "/Cards";
    private const string ImplementedNames = CardData + "/ImplementedCardNames.cs";
    private const string NamedFactory = CardData + "/NamedCardFactory.cs";
    private const string SagaBodies = CardData + "/SagaBinder.LegacyBodies.cs";
    private const string PartialList = CardData + "/SpellTemplates/PartialTemplateBinds.List.cs";
    private const string KeptTemplates = CardData + "/SpellTemplates/PartialTemplateBinds.cs";
    private const string UnchargedCosts = CardData + "/SpellTemplates/UnchargedAdditionalCosts.cs";

    private static HashSet<Entry> SourceRoutes(Ratchet.ITree tree)
    {
        var result = ReadRoutes(tree, compiled: false);
        var compiledNames = result.Where(e => e.Route is Factory or CompiledDefinition)
            .Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        var filelessNames = result.Where(e => e.Route == Json && !compiledNames.Contains(e.Name))
            .Select(e => e.Name).ToArray();
        AddNames(result, JsonOnly, filelessNames);
        return result;
    }

    private static HashSet<Entry> ReadRoutes(Ratchet.ITree tree, bool compiled)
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
        AddNames(result, Inline, NameCases(Root(tree.Read(NamedFactory)), IsName));
        foreach (var (path, text) in tree.Sources([CardData], ".cs"))
        {
            if (!compiled && text.Contains("CardName", StringComparison.Ordinal)
                && (path.StartsWith(Factories + "/", StringComparison.Ordinal)
                    || path.StartsWith(Defined + "/", StringComparison.Ordinal)))
            {
                AddNames(result, path.StartsWith(Defined + "/", StringComparison.Ordinal) ? CompiledDefinition : Factory,
                    RegisteredNames(Root(text), path));
            }

            if (!text.Contains(".Name", StringComparison.Ordinal)) continue;
            if (path.StartsWith(CardData + "/SpellTemplates/", StringComparison.Ordinal))
                AddNames(result, NamedTemplate, NameCases(Root(text), IsCardName));
            else if (Path.GetFileNameWithoutExtension(path).EndsWith("Binder", StringComparison.Ordinal))
                AddNames(result, NamedBinder, NameCases(Root(text), IsCardName));
        }
        if (compiled) return result;

        AddNames(result, Saga, MapNames(Root(tree.Read(SagaBodies)), "LegacyBodies"));
        var partials = Root(tree.Read(PartialList));
        AddNames(result, Partial, ListNames(partials, "Unimplemented"));
        AddNames(result, ImplementedPartial, MapNames(partials, "Implemented"));
        AddNames(result, DeckPartial, MapNames(partials, "BuiltInDeck"));
        AddNames(result, KeptTemplate, ListNames(Root(tree.Read(KeptTemplates)), "KeepTemplate"));
        AddNames(result, UnchargedCost, MapNames(Root(tree.Read(UnchargedCosts)), "List"));
        return result;
    }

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

    private static IEnumerable<string> NameCases(SyntaxNode source, Func<ExpressionSyntax, bool> isName) =>
        source.DescendantNodes().SelectMany(node => node switch
        {
            SwitchExpressionSyntax expression when isName(expression.GoverningExpression) =>
                expression.Arms.SelectMany(arm => PatternNames(arm.Pattern)),
            SwitchStatementSyntax statement when isName(statement.Expression) =>
                statement.Sections.SelectMany(section => section.Labels).SelectMany(label => label switch
                {
                    CaseSwitchLabelSyntax @case when Text(@case.Value) is { } name => [name],
                    CasePatternSwitchLabelSyntax pattern => PatternNames(pattern.Pattern),
                    _ => Array.Empty<string>(),
                }),
            IsPatternExpressionSyntax test when isName(test.Expression) => PatternNames(test.Pattern),
            BinaryExpressionSyntax equality when equality.IsKind(SyntaxKind.EqualsExpression) =>
                isName(equality.Left) && Text(equality.Right) is { } right ? [right]
                : isName(equality.Right) && Text(equality.Left) is { } left ? [left] : [],
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax call, ArgumentList.Arguments: [var argument, ..] }
                when call.Name.Identifier.ValueText == "Equals" && isName(call.Expression)
                    && Text(argument.Expression) is { } compared => [compared],
            _ => Array.Empty<string>(),
        });

    private static bool IsName(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax identifier && identifier.Identifier.ValueText == "name";

    private static bool IsCardName(ExpressionSyntax expression) =>
        expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Name" } member
        && member.Expression.GetLastToken().ValueText is "card" or "entity" or "Entity" or "printing" or "source" or "SourceCard";

    private static IEnumerable<string> PatternNames(PatternSyntax pattern) =>
        pattern.DescendantNodesAndSelf().OfType<ConstantPatternSyntax>().Select(part => Text(part.Expression)).OfType<string>();

    private static string? Text(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
            ? literal.Token.ValueText : null;
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>Move tests from generated class members to required printed-name lookups.</summary>
public sealed class GeneratedCardByName : Rewrite
{
    private const string Generated = "Majik.Core.CardData.Defined.Generated";
    private const string Support = "Majik.TestSupport";

    public override string Name => "generated-card-by-name";
    public override string Description => "Replace generated card members with required printed-name lookups";
    public override bool SkipsFailCheck => true;

    public override bool MayApplyTo(string text) => text.Contains("Generated", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        var imports = new List<UsingDirectiveSyntax>();
        var needsSupport = false;
        var unsupported = false;
        foreach (var usingDirective in file.Root.DescendantNodes().OfType<UsingDirectiveSyntax>())
        {
            var imported = file.Model.GetSymbolInfo(usingDirective.NamespaceOrType).Symbol;
            if (imported is INamespaceSymbol ns && ns.ToDisplayString() == Generated || imported is INamedTypeSymbol type && IsGenerated(type))
                imports.Add(usingDirective);
        }

        foreach (var name in file.Root.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            if (name.FirstAncestorOrSelf<UsingDirectiveSyntax>() is not null) continue;

            var whole = name.Parent is MemberAccessExpressionSyntax access && access.Name == name
                ? (ExpressionSyntax)access : name;
            var binding = file.Model.GetSymbolInfo(whole);
            var symbol = binding.Symbol ?? (binding.CandidateSymbols.Length == 1 ? binding.CandidateSymbols[0] : null);
            if (symbol is INamedTypeSymbol type && IsGenerated(type))
            {
                if (whole.Parent is not MemberAccessExpressionSyntax receiver || receiver.Expression != whole)
                    Skip(name, $"names the type {type.Name}");
                continue;
            }
            if (!IsGenerated(symbol?.ContainingType)) continue;
            if (whole.Ancestors().OfType<InvocationExpressionSyntax>()
                    .Any(call => call.Expression is IdentifierNameSyntax { Identifier.ValueText: "nameof" }))
            {
                Skip(name, "generated member inside nameof");
                continue;
            }

            var literal = PrintedName(symbol!.ContainingType);
            switch (symbol)
            {
                case IFieldSymbol { Name: "CardName", ConstantValue: string }:
                    file.Rewritten(name, "printed-name constant", FileContext.Replace(whole, literal));
                    break;
                case IPropertySymbol { Name: "Definition" }:
                    file.Rewritten(name, "authored definition by name", FileContext.Replace(whole, $"RequiredCard.Definition({literal})"));
                    needsSupport = true;
                    break;
                case IMethodSymbol { Name: "Create", Parameters.Length: 1 } method
                    when whole.Parent is InvocationExpressionSyntax call && call.Expression == whole
                        && call.ArgumentList.Arguments is [var owner]:
                    var returns = method.ReturnType;
                    ExpressionSyntax site = call;
                    if (call.Parent is CastExpressionSyntax cast && file.Model.GetTypeInfo(cast.Type).Type is { } castType
                        && (SymbolEqualityComparer.Default.Equals(castType, returns)
                            || Roslyn.IsCardType(castType) && file.Model.ClassifyConversion(call, castType).IsReference))
                    {
                        returns = castType;
                        site = cast.Parent is ParenthesizedExpressionSyntax parent ? parent : cast;
                    }
                    var typeName = returns.ToMinimalDisplayString(file.Model, whole.SpanStart);
                    file.Rewritten(name, "typed build by name", FileContext.Replace(site, $"RequiredCard.Build<{typeName}>({literal}, {owner.Expression})"));
                    needsSupport = true;
                    break;
                default:
                    Skip(name, $"unsupported generated member {symbol.Name}");
                    break;
            }
        }

        foreach (var attr in file.Root.DescendantNodes(descendIntoTrivia: true).OfType<XmlCrefAttributeSyntax>())
        {
            if (file.Model.GetSymbolInfo(attr.Cref).Symbol is not INamedTypeSymbol type || !IsGenerated(type)) continue;
            file.Rewritten(attr, "printed name in documentation", FileContext.Replace(attr.Parent!, PrintedName(type)));
        }

        if (unsupported) return;
        var insertImport = needsSupport && !((CompilationUnitSyntax)file.Root).Usings
            .Any(d => d.Alias is null && d.StaticKeyword.IsKind(SyntaxKind.None) && d.Name?.ToString() == Support);
        foreach (var directive in imports)
        {
            if (insertImport)
            {
                file.Rewritten(directive, "test helper import", FileContext.Replace(directive, $"using {Support};"));
                insertImport = false;
                continue;
            }

            var span = directive.GetTrailingTrivia().All(t => t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia))
                ? TextSpan.FromBounds(directive.SpanStart, directive.FullSpan.End) : directive.Span;
            file.Rewritten(directive, "generated import removed", FileContext.Replace(span, ""));
        }
        if (insertImport)
            file.Rewritten(file.Root, "test helper import", new Edit(new TextSpan(file.Root.SpanStart, 0), $"using {Support};{file.Eol}"));

        void Skip(SyntaxNode name, string reason)
        {
            unsupported = true;
            file.Skipped(name, reason);
        }
    }

    private static bool IsGenerated(INamedTypeSymbol? type) => type?.ContainingNamespace.ToDisplayString() == Generated;

    private static string PrintedName(INamedTypeSymbol type) => SymbolDisplay.FormatLiteral(
        (string)type.GetMembers("CardName").OfType<IFieldSymbol>().Single().ConstantValue!, quote: true);
}

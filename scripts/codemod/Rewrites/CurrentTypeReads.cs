using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>Moves type reads to the shared rules path (CR 613.1a, 613.1d).
/// Exclude named copiable-value and last-known reads when sweeping a project.</summary>
public sealed class CurrentTypeReads : Rewrite
{
    private const string CardsNamespace = "Majik.Core.Cards";

    public override string Name => "current-type-reads";
    public override string Description => "Read Card/ICard type predicates and collections through CurrentTypes";

    public override bool MayApplyTo(string text) => text.Contains("HasType", StringComparison.Ordinal)
        || text.Contains("HasSubtype", StringComparison.Ordinal)
        || text.Contains("HasSupertype", StringComparison.Ordinal)
        || text.Contains("CardTypes", StringComparison.Ordinal)
        || text.Contains("Subtypes", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        var importsCards = file.Root is CompilationUnitSyntax root
            && root.Usings.Any(u => u.Alias is null && u.Name?.ToString() == CardsNamespace);
        var currentTypes = importsCards ? "CurrentTypes" : $"global::{CardsNamespace}.CurrentTypes";

        foreach (var member in file.Root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
        {
            var name = member.Name.Identifier.ValueText;
            if (name is "CardTypes" or "Subtypes")
            {
                if (file.Model.GetSymbolInfo(member).Symbol is IPropertySymbol p && IsCardMember(p))
                {
                    var read = name == "CardTypes" ? "Types" : name;
                    file.Rewritten(member, $"reads {name} through CurrentTypes",
                        FileContext.Replace(member.Span, $"{currentTypes}.{read}({member.Expression})"));
                }
                continue;
            }
            if (name is not ("HasType" or "HasSubtype" or "HasSupertype")) continue;
            if (member.Parent is InvocationExpressionSyntax call && call.Expression == member)
            {
                var symbol = file.Model.GetSymbolInfo(call).Symbol;
                if (symbol is null)
                    file.Skipped(call, "does not bind to Card or ICard's type predicate");
                if (symbol is not IMethodSymbol { IsStatic: false } method || !IsCardMember(method))
                    continue;
                if (call.ArgumentList.Arguments.Count != 1)
                {
                    file.Skipped(call, "expected one type argument");
                    continue;
                }

                var prefix = TextSpan.FromBounds(member.SpanStart, call.ArgumentList.OpenParenToken.Span.End);
                file.Rewritten(call, $"reads {name} through CurrentTypes",
                    FileContext.Replace(prefix, $"{currentTypes}.{name}({member.Expression}, "));
                continue;
            }

            if (file.Model.GetSymbolInfo(member).Symbol is not IMethodSymbol { IsStatic: false } group
                || !IsCardMember(group)) continue;
            if (member.Parent is not ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax use }
                || file.Model.GetSymbolInfo(use).Symbol is not IMethodSymbol linq
                || linq.Name is not ("Any" or "All")
                || !Roslyn.IsType((linq.ReducedFrom ?? linq).ContainingType, "System.Linq", "Enumerable")
                || file.Model.GetSymbolInfo(member.Expression).Symbol is not (ILocalSymbol or IParameterSymbol))
            {
                file.Skipped(member, "method group needs a stable local or parameter in Enumerable.Any or All");
                continue;
            }

            var parameter = "candidateType";
            for (var suffix = 2; file.Model.LookupSymbols(member.SpanStart, name: parameter).Length > 0; suffix++)
                parameter = $"candidateType{suffix}";
            file.Rewritten(member, $"reads {name} through CurrentTypes",
                FileContext.Replace(member.Span, $"{parameter} => {currentTypes}.{name}({member.Expression}, {parameter})"));
        }
    }

    private static bool IsCardMember(ISymbol symbol) =>
        Roslyn.IsType(symbol.ContainingType, CardsNamespace, "Card")
        || Roslyn.IsType(symbol.ContainingType, CardsNamespace, "ICard");
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>Moves reviewed battlefield type predicates to the shared rules read (CR 613.1a, 613.1d).
/// Pass only files whose matching calls have been checked to read the battlefield.</summary>
public sealed class CurrentTypeReads : Rewrite
{
    private const string CardsNamespace = "Majik.Core.Cards";

    public override string Name => "current-type-reads";
    public override string Description => "In reviewed files, read Card/ICard types through CurrentTypes";

    public override bool MayApplyTo(string text) => text.Contains(".HasType(", StringComparison.Ordinal)
        || text.Contains(".HasSubtype(", StringComparison.Ordinal)
        || text.Contains(".HasSupertype(", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        var importsCards = file.Root is CompilationUnitSyntax root
            && root.Usings.Any(u => u.Alias is null && u.Name?.ToString() == CardsNamespace);
        var currentTypes = importsCards ? "CurrentTypes" : $"global::{CardsNamespace}.CurrentTypes";

        foreach (var call in file.Root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (call.Expression is not MemberAccessExpressionSyntax member) continue;
            var name = member.Name.Identifier.ValueText;
            if (name is not ("HasType" or "HasSubtype" or "HasSupertype")) continue;
            var symbol = file.Model.GetSymbolInfo(call).Symbol;
            if (symbol is IMethodSymbol { IsStatic: true }) continue;
            if (symbol is not IMethodSymbol method
                || !(Roslyn.IsType(method.ContainingType, CardsNamespace, "Card")
                    || Roslyn.IsType(method.ContainingType, CardsNamespace, "ICard")))
            {
                file.Skipped(call, "does not bind to Card or ICard's type predicate");
                continue;
            }
            if (call.ArgumentList.Arguments is not [{ NameColon: null }])
            {
                file.Skipped(call, "the type argument must be positional");
                continue;
            }

            var prefix = TextSpan.FromBounds(member.SpanStart, call.ArgumentList.OpenParenToken.Span.End);
            file.Rewritten(call, $"reads {name} through CurrentTypes",
                FileContext.Replace(prefix, $"{currentTypes}.{name}({member.Expression}, "));
        }
    }
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Codemod.Rewrites;

/// <summary>
/// The pool's implemented flag became the one answer to "is this card
/// playable". A sweep or a guard that read it as "the engine has rules for
/// this card" says so: <c>row.IsImplemented</c> becomes <c>row.HasRules</c>,
/// <c>repo.IsImplemented(name)</c> becomes <c>repo.HasRules(name)</c>, and
/// <c>repo.Search(q, implementedOnly: true, limit)</c> becomes
/// <c>repo.SearchWithRules(q, limit)</c>.
///
/// <para><b>Leaves</b> an assignment of the property (a row built by hand),
/// and a read inside a method named <c>IsImplemented</c> (a repository that
/// answers for another).</para>
/// </summary>
public sealed class CardsWithRules : Rewrite
{
    private const string Flag = "IsImplemented";
    private const string Ns = "Majik.Core.CardData";

    public override string Name => "cards-with-rules";

    public override string Description => "a read of the implemented flag for a sweep becomes HasRules / SearchWithRules";

    public override bool MayApplyTo(string text) =>
        text.Contains(Flag, StringComparison.Ordinal) || text.Contains("Search(", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        foreach (var name in file.Root.DescendantNodes().OfType<SimpleNameSyntax>())
        {
            var text = name.Identifier.ValueText;
            if (text == Flag) Read(file, name);
            else if (text == "Search" && name.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax call } access
                && access.Name == name) Search(file, call, access);
        }
    }

    private static void Read(FileContext file, SimpleNameSyntax name)
    {
        var access = name.Parent is MemberAccessExpressionSyntax m && m.Name == name ? m : null;
        var pattern = name.Parent is NameColonSyntax { Parent: SubpatternSyntax };
        if (access is null && !pattern) return;
        var info = file.Model.GetSymbolInfo(name);
        var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        var ofRow = symbol is IPropertySymbol row && Roslyn.IsType(row.ContainingType, Ns, "CardEntity");
        var ofRepository = symbol is IMethodSymbol method && Roslyn.IsOrImplements(method.ContainingType, Ns, "ICardRepository");
        if (!ofRow && !ofRepository) return;
        if (access?.Parent is AssignmentExpressionSyntax assignment && assignment.Left == access)
        {
            file.Skipped(name, "an assignment of the flag");
            return;
        }
        if (name.Ancestors().OfType<MethodDeclarationSyntax>().Any(d => d.Identifier.ValueText == Flag))
        {
            file.Skipped(name, "a repository that answers for another");
            return;
        }
        file.Rewritten(name, ofRow ? "row.HasRules" : "repository.HasRules", FileContext.Replace(name, "HasRules"));
    }

    private static void Search(FileContext file, InvocationExpressionSyntax call, MemberAccessExpressionSyntax access)
    {
        var args = call.ArgumentList.Arguments;
        var only = Roslyn.NamedArgument(call.ArgumentList, "implementedOnly") ?? (args.Count > 1 && args[1].NameColon is null ? args[1] : null);
        if (only?.Expression.IsKind(SyntaxKind.TrueLiteralExpression) != true) return;
        var info = file.Model.GetSymbolInfo(call);
        var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        if (symbol is not IMethodSymbol method || !Roslyn.IsOrImplements(method.ContainingType, Ns, "ICardRepository")) return;
        var query = Roslyn.NamedArgument(call.ArgumentList, "q") ?? (args[0].NameColon is null ? args[0] : null);
        var limit = Roslyn.NamedArgument(call.ArgumentList, "limit") ?? (args.Count > 2 && args[2].NameColon is null ? args[2] : null);
        if (query is null || limit is null || args.Count != 3)
        {
            file.Skipped(call, "a search with filters or without a written limit");
            return;
        }
        var kept = new List<string>();
        if (!query.Expression.IsKind(SyntaxKind.NullLiteralExpression)) kept.Add("q: " + query.Expression);
        if (limit.Expression.ToString() != "int.MaxValue") kept.Add("limit: " + limit.Expression);
        file.Rewritten(call, "SearchWithRules", FileContext.Replace(access.Name, "SearchWithRules"),
            FileContext.Replace(call.ArgumentList, "(" + string.Join(", ", kept) + ")"));
    }
}

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Codemod.Rewrites;

/// <summary>
/// #5857 — the price a permission to cast from another zone charges is not an
/// exile matter: a card given flashback in a graveyard says it too. The enum
/// <c>ExileCastPrice</c> is named <c>PermittedCastPrice</c>.
///
/// <para><b>Rewrites</b> every identifier <c>ExileCastPrice</c> that names the
/// type, in code and in doc comment references. One that does not bind is taken
/// to be the type.</para>
///
/// <para><b>Leaves</b>, with the reason: a member, variable or parameter of the
/// same name.</para>
/// </summary>
public sealed class RenameCastPrice : Rewrite
{
    private const string Old = "ExileCastPrice";
    private const string New = "PermittedCastPrice";

    public override string Name => "rename-cast-price";

    public override string Description => $"the enum `{Old}` is named `{New}` (#5857)";

    public override bool MayApplyTo(string text) => text.Contains(Old, StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        foreach (var token in file.Root.DescendantTokens(descendIntoTrivia: true))
        {
            if (!token.IsKind(SyntaxKind.IdentifierToken) || token.ValueText != Old || token.Parent is not { } site) continue;
            if (NamesSomethingElse(file.Model, site))
            {
                file.Skipped(site, "a member or variable of that name, not the enum");
                continue;
            }

            file.Rewritten(site, "renamed", FileContext.Replace(token, New));
        }
    }

    private static bool NamesSomethingElse(SemanticModel model, SyntaxNode site) =>
        site is VariableDeclaratorSyntax or PropertyDeclarationSyntax or ParameterSyntax or MethodDeclarationSyntax
        || (site is SimpleNameSyntax name && model.GetSymbolInfo(name).Symbol is not (null or INamedTypeSymbol));
}

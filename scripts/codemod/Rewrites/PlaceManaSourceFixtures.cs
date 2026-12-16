using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Codemod.Rewrites;

/// <summary>
/// A mana ability is activated only from where it works and by who may activate it (CR 113.6, 602.2, 605.3a;
/// #6186): a test that builds a source and activates its ability must put the source on its owner's battlefield.
/// </summary>
public sealed class PlaceManaSourceFixtures : Rewrite
{
    private static readonly string[] Calls = ["ActivateManaAbility", "ActivateManaAbilityAsync", "CanActivateManaAbility"];

    public override string Name => "place-mana-source-fixtures";
    public override string Description => "Put the permanent whose mana ability a test activates on its owner's battlefield";
    public override bool MayApplyTo(string text) => text.Contains("ManaAbilityActivator", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        foreach (var method in file.Root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
        {
            var sources = new Dictionary<ILocalSymbol, InvocationExpressionSyntax>(SymbolEqualityComparer.Default);
            foreach (var call in method.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (file.Model.GetSymbolInfo(call).Symbol is not IMethodSymbol target
                    || !Roslyn.IsType(target.ContainingType, "Majik.Core.Services", "ManaAbilityActivator")
                    || !Calls.Contains(target.Name)) continue;
                if (call.ArgumentList.Arguments.Count == 0)
                {
                    file.Skipped(call, "the call names no ability");
                    continue;
                }
                var found = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
                Trace(file, call.ArgumentList.Arguments[0].Expression, found, []);
                if (found.Count == 0) file.Skipped(call, "no local permanent leads to the ability");
                foreach (var local in found) sources.TryAdd(local, call);
            }

            foreach (var (local, call) in sources)
            {
                if (local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is not VariableDeclaratorSyntax declarator
                    || declarator.Parent?.Parent is not LocalDeclarationStatementSyntax { Parent: BlockSyntax block } statement)
                {
                    file.Skipped(call, "the source is not declared as a statement of a block");
                    continue;
                }

                // A game the test built places it as a starting position: no entry replacement (Arena of Glory
                // enters tapped) and no trigger. A bare player has the zone itself.
                var place = TestGameOf(file, method) is { } game
                    ? $"{game}.Place({local.Name}.Owner!, {local.Name}, Majik.Core.Zones.ZoneType.Battlefield);"
                    : $"{local.Name}.Owner!.Zones.Battlefield.AddCard({local.Name});";
                if (block.Statements.Any(s => s.ToString() == place)) continue;
                var line = file.Tree.GetText().Lines.GetLineFromPosition(statement.SpanStart);
                var indent = file.Tree.GetText().ToString(Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(line.Start, statement.SpanStart));
                file.Rewritten(statement, "put the source on its owner's battlefield",
                    FileContext.Replace(statement, statement + file.Eol + indent + place));
            }
        }
    }

    // The field or property of the test class that holds the game the test built (Majik.TestSupport.TestGame).
    private static string? TestGameOf(FileContext file, SyntaxNode method)
    {
        if (method.Parent is not TypeDeclarationSyntax type) return null;
        foreach (var member in type.Members)
        {
            var (name, typeSyntax) = member switch
            {
                FieldDeclarationSyntax { Declaration: { Variables: [{ } v] } d } => (v.Identifier.Text, d.Type),
                PropertyDeclarationSyntax p => (p.Identifier.Text, p.Type),
                _ => ((string?)null, (TypeSyntax?)null),
            };
            if (name is not null && typeSyntax is not null
                && Roslyn.IsType(file.Model.GetTypeInfo(typeSyntax).Type, "Majik.TestSupport", "TestGame")) return name;
        }
        return null;
    }

    // The permanents a name leads to: itself, or the ones the expression that gave it a value names.
    private static void Trace(FileContext file, SyntaxNode expression, HashSet<ILocalSymbol> found, HashSet<ILocalSymbol> seen)
    {
        foreach (var name in expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            if (file.Model.GetSymbolInfo(name).Symbol is not ILocalSymbol local || !seen.Add(local)) continue;
            if (IsPermanent(local.Type)) found.Add(local);
            else if (local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax() is VariableDeclaratorSyntax { Initializer: { } init })
                Trace(file, init.Value, found, seen);
        }
    }

    private static bool IsPermanent(ITypeSymbol? type)
    {
        for (var t = type; t is not null; t = t.BaseType)
            if (Roslyn.IsType(t, "Majik.Core.Cards", "Permanent")) return true;
        return false;
    }
}

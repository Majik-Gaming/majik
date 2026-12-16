using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Codemod.Rewrites;

public sealed class AttachActivationFixtures : Rewrite
{
    public override string Name => "attach-activation-fixtures";
    public override string Description => "Attach activated abilities made by the suppression tests to their test source";
    public override bool MayApplyTo(string text) => text.Contains("new ActivatedAbility(", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        foreach (var creation in file.Root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>())
        {
            if (file.Model.GetSymbolInfo(creation).Symbol is not IMethodSymbol ctor
                || !Roslyn.IsType(ctor.ContainingType, "Majik.Core.Abilities", "ActivatedAbility")) continue;

            if (creation.Parent is not EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax variable }
                || variable.Parent?.Parent is not LocalDeclarationStatementSyntax { Parent: BlockSyntax block } statement
                || creation.ArgumentList?.Arguments.FirstOrDefault()?.Expression is not IdentifierNameSyntax source)
            {
                file.Skipped(creation, "needs a standalone ability declaration and a named source");
                continue;
            }

            var attach = $"{source}.AddAbility({variable.Identifier.Text});";
            if (block.Statements.Any(s => s.ToString() == attach)) continue;
            var line = file.Tree.GetText().Lines.GetLineFromPosition(statement.SpanStart);
            var indent = file.Tree.GetText().ToString(Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(line.Start, statement.SpanStart));
            file.Rewritten(creation, "attach the test ability to its source",
                FileContext.Replace(statement, statement + file.Eol + indent + attach));
        }
    }
}

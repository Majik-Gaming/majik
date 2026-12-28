using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Codemod.Rewrites;

/// <summary>Keeps each rejected construction available both as C# and as schema inputs.</summary>
public sealed class DefinitionRefusals : Rewrite
{
    public override string Name => "definition-refusals";
    public override string Description => "wrap a RecordCase's refused construction in Refuse";

    public override bool MayApplyTo(string text) => text.Contains("IEnumerable<Action> Refused()", StringComparison.Ordinal);

    public override void Visit(FileContext file)
    {
        foreach (var method in file.Root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (method.Identifier.ValueText != "Refused" || method.ReturnType.ToString() != "IEnumerable<Action>")
                continue;
            var lambdas = method.DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>().ToArray();
            if (lambdas.Any(lambda => lambda.Body is not ExpressionSyntax || Body(lambda) is WithExpressionSyntax
                || lambda.DescendantNodes().Any(node => node is ArgumentSyntax { NameColon: not null }
                    or TupleExpressionSyntax or CollectionExpressionSyntax)))
            {
                file.Skipped(method, "write a direct constructor with positional arguments and a regular initializer in the refusal");
                continue;
            }

            var rewritten = method.ReplaceNodes(lambdas, (lambda, _) =>
                SyntaxFactory.ParseExpression($"Refuse(() => {Body(lambda)})").WithTriviaFrom(lambda));
            rewritten = rewritten.WithReturnType(SyntaxFactory.ParseTypeName("IEnumerable<RefusedDefinition>")
                .WithTriviaFrom(method.ReturnType));
            file.Rewritten(method, "give both construction paths the same inputs", FileContext.Replace(method, rewritten.ToString()));
        }
    }

    private static ExpressionSyntax Body(ParenthesizedLambdaExpressionSyntax lambda) =>
        lambda.Body is AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.ValueText: "_" } } assignment
            ? assignment.Right : (ExpressionSyntax)lambda.Body;
}

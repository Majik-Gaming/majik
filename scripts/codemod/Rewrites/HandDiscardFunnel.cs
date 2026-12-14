using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Codemod.Rewrites;

/// <summary>
/// CR 701.9 — a card taken from a hand and put into its graveyard by hand is a discard that nothing
/// sees. It becomes <c>Fx.DiscardCard</c>. A site that takes a card nobody was asked for is left: the
/// player chooses first (CR 701.9a), and <c>DiscardChoiceGuardTests</c> would refuse the call.
/// </summary>
public sealed partial class HandDiscardFunnel : Rewrite
{
    public override string Name => "hand-discard-funnel";
    public override string Description => "A hand-to-graveyard move made by hand becomes Fx.DiscardCard.";
    public override bool MayApplyTo(string text) => text.Contains("Hand.RemoveCard(") && text.Contains("Graveyard.AddCard(");

    // DiscardChoiceGuardTests' own test of where a method gets its card from a seat.
    [GeneratedRegex(@"\bAsk\w*\(|\bChoose\w*\(|DiscardChoice\.|EachPlayer\.|\bDecision\b|ChooseOne<|ChooseSome<|\b(May)?FromHandAsync\(|PlayerDecisions\.")]
    private static partial Regex Asks();

    public override void Visit(FileContext file)
    {
        if (file.RelativePath.EndsWith("Primitives/Fx.cs", StringComparison.Ordinal)) return; // the funnel itself

        var imported = file.Root.DescendantNodes().OfType<UsingDirectiveSyntax>()
            .Any(u => u.Name?.ToString() == "Majik.Core.Primitives");
        foreach (var block in file.Root.DescendantNodes().OfType<BlockSyntax>())
        {
            var statements = block.Statements;
            for (var i = 0; i + 1 < statements.Count; i++)
            {
                if (ZoneCall(statements[i], "Hand", "RemoveCard") is not { } from
                    || ZoneCall(statements[i + 1], "Graveyard", "AddCard") is not { } to
                    || from.Player != to.Player || from.Card.ToString() != to.Card.ToString()) continue;
                var card = from.Card.ToString();
                var last = i + 2 < statements.Count && IsSetZone(statements[i + 2], card) ? statements[i + 2] : statements[i + 1];
                if (!GivenByTheCaller(statements[i], from.Card) && !MemberAsks(statements[i]))
                {
                    file.Skipped(statements[i], "takes the card without asking the player (CR 701.9a): choose it with DiscardChoice first");
                    continue;
                }
                var span = Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(statements[i].SpanStart, last.Span.End);
                if (block.DescendantTrivia().Any(t => span.Contains(t.Span)
                    && t.Kind() is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia))
                {
                    file.Skipped(statements[i], "a comment between the statements");
                    continue;
                }
                var funnel = imported ? "Fx" : "Majik.Core.Primitives.Fx";
                file.Rewritten(statements[i], "one discard through the funnel",
                    FileContext.Replace(span, $"{funnel}.DiscardCard({from.Player}, {card}, wasCost: false);"));
            }
        }
    }

    private static (string Player, ExpressionSyntax Card)? ZoneCall(StatementSyntax statement, string zone, string method) =>
        statement is ExpressionStatementSyntax
        {
            Expression: InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax
                {
                    Name.Identifier.ValueText: var called,
                    Expression: MemberAccessExpressionSyntax
                    {
                        Name.Identifier.ValueText: var held,
                        Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Zones" } zones,
                    },
                },
                ArgumentList.Arguments: [var argument],
            },
        } && called == method && held == zone
            ? (zones.Expression.ToString(), argument.Expression) : null;

    private static bool IsSetZone(StatementSyntax statement, string card) =>
        statement is ExpressionStatementSyntax
        {
            Expression: InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "SetZone" } set,
                ArgumentList.Arguments: [var zone],
            },
        } && set.Expression.ToString() == card && zone.ToString().EndsWith("ZoneType.Graveyard", StringComparison.Ordinal);

    private static bool GivenByTheCaller(SyntaxNode site, ExpressionSyntax card) =>
        card is IdentifierNameSyntax id && site.Ancestors().SelectMany(static a => a switch
        {
            BaseMethodDeclarationSyntax method => method.ParameterList.Parameters.Select(static p => p.Identifier.Text),
            LocalFunctionStatementSyntax local => local.ParameterList.Parameters.Select(static p => p.Identifier.Text),
            ParenthesizedLambdaExpressionSyntax lambda => lambda.ParameterList.Parameters.Select(static p => p.Identifier.Text),
            SimpleLambdaExpressionSyntax lambda => [lambda.Parameter.Identifier.Text],
            _ => Enumerable.Empty<string>(),
        }).Contains(id.Identifier.Text);

    private static bool MemberAsks(SyntaxNode site) =>
        site.Ancestors().OfType<MemberDeclarationSyntax>().FirstOrDefault(static m => m is not TypeDeclarationSyntax)
            is { } member && Asks().IsMatch(member.ToString());
}

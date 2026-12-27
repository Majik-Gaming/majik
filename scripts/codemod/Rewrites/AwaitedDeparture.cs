using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Majik.Codemod.Rewrites.ResolutionAwaiter;

namespace Majik.Codemod.Rewrites;

/// <summary>
/// A synchronous departure from the battlefield becomes the awaited move of the resolving
/// instruction (CR 610.3). The function around it becomes asynchronous: an effect's lambda
/// with the resolution it is given, a private method by taking that resolution from every
/// caller. A site converts with everything it needs or not at all.
/// </summary>
public sealed class AwaitedDeparture : Rewrite
{
    public override string Name => "awaited-departure";
    public override string Description =>
        "Make a departure in an effect the awaited move (MoveToGraveyardAsync, SacrificeAsync, MoveCardAsync, ...).";
    public override bool MayApplyTo(string text) => Departures.Keys.Any(text.Contains);

    private const string Rc = "Majik.Core.Abilities.ResolutionContext";

    // Each departure and the position its awaited form takes the resolution at (-1: the last argument).
    private static readonly Dictionary<string, (string[] Types, int At)> Departures = new()
    {
        ["MoveToGraveyard"] = (["Majik.Core.Primitives.Fx", "Majik.Core.CardData.OracleSpellBinder"], -1),
        ["MoveToExile"] = (["Majik.Core.Primitives.Fx", "Majik.Core.CardData.OracleSpellBinder"], -1),
        ["Sacrifice"] = (["Majik.Core.Primitives.Fx", "Majik.Core.Services.ZoneService"], -1),
        ["SacrificeIfYouControl"] = (["Majik.Core.Primitives.Fx"], -1),
        ["BounceToHand"] = (["Majik.Core.Primitives.Fx"], 1),
        ["MoveCard"] = (["Majik.Core.Services.ZoneService"], 3),
        ["MoveCardTo"] = (["Majik.Core.Services.ZoneService"], 2),
        ["MoveCardsTo"] = (["Majik.Core.Services.ZoneService"], 1),
    };

    // The helpers that take several cards as one event.
    private static readonly HashSet<string> Batches = ["MoveToGraveyard", "MoveToExile", "Sacrifice"];

    private sealed class Pass(FileContext file)
    {
        private readonly ResolutionAwaiter _awaiter = new(file);

        public void Run()
        {
            foreach (var call in file.Root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (file.Model.GetSymbolInfo(call).Symbol is not IMethodSymbol called || !IsDeparture(called, call)) continue;
                if (Enclosing(call) is not { } function)
                {
                    file.Skipped(call, "outside a method");
                    continue;
                }
                if (function is MethodDeclarationSyntax own
                    && file.Model.GetDeclaredSymbol(own) is { } self && IsHelper(self)) continue; // the helper itself, or its awaited form outside a game
                if (call.Ancestors().TakeWhile(a => a != function).Any(InOneEvent))
                {
                    file.Skipped(call, "in a simultaneous scope: name every card in one awaited move");
                    continue;
                }
                var conversion = _awaiter.Convert(function);
                if (conversion.Refused is { } why)
                {
                    file.Skipped(call, why);
                    continue;
                }
                var loop = call.Ancestors().TakeWhile(a => a != function)
                    .FirstOrDefault(a => a is ForEachStatementSyntax or ForStatementSyntax or WhileStatementSyntax);
                if (loop is not null)
                {
                    if (loop is ForEachStatementSyntax each && Batch(each, call, called, conversion.Context!) is { } batch)
                        file.Rewritten(call, "one event for the whole loop", [.. conversion.Edits, batch]);
                    else if (Collect(function, call, called, conversion.Context!) is { } collected)
                        file.Rewritten(call, "one event after the loop", [.. conversion.Edits, .. collected]);
                    else file.Skipped(call, "in a loop: name every card in one awaited move");
                    continue;
                }
                var at = Departures[called.Name].At;
                var takesContext = called.Parameters.Any(p => p.Type.ToDisplayString() == Rc);
                if (AwaitCall(call, called.Name + "Async", takesContext ? null : conversion.Context, at) is { } edits)
                    file.Rewritten(call, "awaited", [.. conversion.Edits, .. edits]);
                else file.Skipped(call, "named arguments before the resolution");
            }
        }

        private static bool InOneEvent(SyntaxNode node) =>
            node is UsingStatementSyntax use && (use.Declaration?.ToString() ?? use.Expression?.ToString() ?? "").Contains("Simultaneously")
            || node is BlockSyntax block && block.Statements.OfType<LocalDeclarationStatementSyntax>()
                .Any(s => s.UsingKeyword != default && s.ToString().Contains("Simultaneously"));

        private static bool IsHelper(IMethodSymbol method) =>
            Departures.TryGetValue(method.Name.EndsWith("Async", StringComparison.Ordinal) ? method.Name[..^5] : method.Name, out var known) && known.Types.Contains(method.ContainingType.ToDisplayString());

        private static bool IsDeparture(IMethodSymbol method, InvocationExpressionSyntax call)
        {
            if (!Departures.ContainsKey(method.Name) || !IsHelper(method)) return false;
            if (method.Name is not ("MoveCard" or "MoveCardTo")) return true;
            return Zone(method, call, "toZone") != "Battlefield" && Zone(method, call, "fromZone") is null or "Battlefield";
        }

        // The zone a move names in the source; null when it is only known while the game runs.
        private static string? Zone(IMethodSymbol method, InvocationExpressionSyntax call, string parameter)
        {
            var index = method.Parameters.ToList().FindIndex(p => p.Name == parameter);
            if (index < 0) return null;
            var value = (Roslyn.NamedArgument(call.ArgumentList, parameter)
                ?? (index < call.ArgumentList.Arguments.Count ? call.ArgumentList.Arguments[index] : null))?.Expression;
            return value is MemberAccessExpressionSyntax zone && zone.Expression.ToString().EndsWith("ZoneType", StringComparison.Ordinal)
                ? zone.Name.Identifier.Text : null;
        }

        // `foreach (var c in cards) [if (test)] Move(c, ...)` is one instruction for all of them.
        private Edit? Batch(ForEachStatementSyntax loop, InvocationExpressionSyntax call, IMethodSymbol called, string context)
        {
            if (!Batches.Contains(called.Name) || call.ArgumentList.Arguments.Count == 0) return null;
            var body = Only(loop.Statement);
            string? test = null;
            if (body is IfStatementSyntax { Else: null } condition && !condition.Condition.DescendantNodesAndSelf().OfType<PatternSyntax>()
                    .SelectMany(p => p.DescendantNodesAndSelf()).Any(n => n is SingleVariableDesignationSyntax))
            {
                test = condition.Condition.ToString();
                body = Only(condition.Statement);
            }
            var arguments = call.ArgumentList.Arguments;
            if (body is not ExpressionStatementSyntax only || only.Expression != call
                || arguments[0].Expression.ToString() != loop.Identifier.Text
                || arguments.Skip(1).Any(a => a.DescendantNodes().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.Text == loop.Identifier.Text)))
                return null;
            if (!IsCards(file.Model.GetTypeInfo(loop.Expression).Type) || HasComment(loop.Statement)) return null;
            var cards = loop.Expression.ToString() + (test is null ? "" : $".Where({loop.Identifier.Text} => {test})");
            var rest = string.Concat(arguments.Skip(1).Select(a => ", " + a));
            return new(loop.Span, $"await {call.Expression}Async({cards}.ToList<ICard>(){rest}, {context}).ConfigureAwait(false);");
        }

        // A longer loop picks its cards; they leave together when it is done. Not when the loop waits for
        // an answer (what is left to choose from changes) or goes on with the card it moved.
        private static Edit[]? Collect(SyntaxNode function, InvocationExpressionSyntax call, IMethodSymbol called, string context)
        {
            if (!Batches.Contains(called.Name) || call.Parent is not ExpressionStatementSyntax statement) return null;
            var outer = call.Ancestors().TakeWhile(a => a != function)
                .Last(a => a is ForEachStatementSyntax or ForStatementSyntax or WhileStatementSyntax);
            var arguments = call.ArgumentList.Arguments;
            if (outer.Parent is not BlockSyntax around || outer is not StatementSyntax loop
                || outer.DescendantNodes().Any(n => n is AwaitExpressionSyntax or TryStatementSyntax)
                || outer.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(i =>
                    i.Expression.ToString() == call.Expression.ToString()) != 1
                || arguments.Skip(1).Any(a => a.Expression is not MemberAccessExpressionSyntax
                    && !around.Statements.TakeWhile(s => s != loop).Any(s => s.ToString().Contains(a.ToString() + " =")))) return null;
            var card = arguments[0].Expression.ToString();
            if (statement.Parent is BlockSyntax body && body.Statements.SkipWhile(s => s != statement).Skip(1)
                    .Any(s => s.DescendantNodes().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.Text == card))) return null;
            if (function.DescendantTokens().Any(t => t.Text == "leaving")) return null;
            var indent = new string(' ', outer.GetLocation().GetLineSpan().StartLinePosition.Character);
            var rest = string.Concat(arguments.Skip(1).Select(a => ", " + a));
            return
            [
                new(new TextSpan(outer.SpanStart, 0), $"var leaving = new List<ICard>();\n{indent}"),
                FileContext.Replace(call, $"leaving.Add({card})"),
                new(new TextSpan(outer.Span.End, 0), $"\n{indent}await {call.Expression}Async(leaving{rest}, {context}).ConfigureAwait(false);"),
            ];
        }

        private static StatementSyntax? Only(StatementSyntax statement) =>
            statement is BlockSyntax block ? block.Statements.Count == 1 ? block.Statements[0] : null : statement;

        private static bool HasComment(SyntaxNode node) =>
            node.DescendantTrivia().Any(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia));

        private static bool IsCards(ITypeSymbol? type) => type is not null
            && type.AllInterfaces.Append(type).OfType<INamedTypeSymbol>().Any(i =>
                i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T
                && Roslyn.IsCardType(i.TypeArguments[0]));

    }

    public override void Visit(FileContext file) => new Pass(file).Run();
}

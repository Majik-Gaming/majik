using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>Propagate an awaited operation through its effect and local helper calls.</summary>
internal sealed class ResolutionAwaiter(FileContext file, bool draws = false)
{
    private const string Rc = "Majik.Core.Abilities.ResolutionContext";
    private const string EffectType = "Majik.Core.Abilities.Effect";

    internal sealed record Conversion(string? Context, IReadOnlyList<Edit> Edits, string? Refused = null);
    private readonly Dictionary<SyntaxNode, Conversion> _functions = [];
    private readonly HashSet<SyntaxNode> _open = [];

    internal static SyntaxNode? Enclosing(SyntaxNode node) => node.Ancestors().FirstOrDefault(a =>
        a is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or BaseMethodDeclarationSyntax or AccessorDeclarationSyntax);

    // ---- the call ------------------------------------------------------

    // `call(args)` becomes `await callAsync(args, context).ConfigureAwait(false)`.
    internal static Edit[]? AwaitCall(InvocationExpressionSyntax call, string name, string? context, int at)
    {
        var edits = new List<Edit>();
        var arguments = call.ArgumentList.Arguments;
        if (context is not null)
        {
            var index = at < 0 ? arguments.Count : at;
            if (index > arguments.Count || arguments.Take(index).Any(a => a.NameColon is not null)) return null;
            var place = index == 0 ? call.ArgumentList.OpenParenToken.Span.End : arguments[index - 1].Span.End;
            edits.Add(new(new TextSpan(place, 0), index == 0 ? (arguments.Count == 0 ? context : context + ", ") : ", " + context));
        }
        var callee = call.Expression switch
        {
            MemberAccessExpressionSyntax m => m.Name,
            MemberBindingExpressionSyntax b => b.Name,
            var simple => simple,
        };
        SyntaxNode whole = call;
        string before = "await ", after = ".ConfigureAwait(false)";
        if (call.FirstAncestorOrSelf<ConditionalAccessExpressionSyntax>() is { } conditional && conditional.WhenNotNull.Span.Contains(call.Span)
            && call.Expression is MemberBindingExpressionSyntax)
        {
            whole = conditional;
            before = "await (";
            after = " ?? ValueTask.CompletedTask).ConfigureAwait(false)";
        }
        if (whole.Parent is MemberAccessExpressionSyntax or ConditionalAccessExpressionSyntax or ElementAccessExpressionSyntax)
            (before, after) = ("(" + before, after + ")");
        if (callee.SpanStart == whole.SpanStart) edits.Add(new(((SimpleNameSyntax)callee).Identifier.Span, before + name));
        else
        {
            edits.Add(new(((SimpleNameSyntax)callee).Identifier.Span, name));
            edits.Add(new(new TextSpan(whole.SpanStart, 0), before));
        }
        edits.Add(new(new TextSpan(whole.Span.End, 0), after));
        return [.. edits];
    }

    // ---- the function around it ----------------------------------------

    internal Conversion Convert(SyntaxNode function)
    {
        if (_functions.TryGetValue(function, out var known)) return known;
        if (!_open.Add(function)) return Refuse("called by itself");
        var made = function switch
        {
            AnonymousFunctionExpressionSyntax lambda => Lambda(lambda),
            MethodDeclarationSyntax or LocalFunctionStatementSyntax => Method(function),
            _ => Refuse("in a constructor, operator or accessor"),
        };
        _open.Remove(function);
        return _functions[function] = made;
    }

    private static Conversion Refuse(string reason) => new(null, [], reason);

    private string? ContextOf(SyntaxNode function)
    {
        for (SyntaxNode? at = function; at is not null; at = Enclosing(at))
        {
            var parameters = at switch
            {
                SimpleLambdaExpressionSyntax s => [s.Parameter],
                ParenthesizedLambdaExpressionSyntax p => p.ParameterList.Parameters.ToArray(),
                LocalFunctionStatementSyntax l => l.ParameterList.Parameters.ToArray(),
                BaseMethodDeclarationSyntax m => m.ParameterList.Parameters.ToArray(),
                _ => Array.Empty<ParameterSyntax>(),
            };
            foreach (var parameter in parameters)
                if (file.Model.GetDeclaredSymbol(parameter) is IParameterSymbol { Type: var type } && type.ToDisplayString() == Rc)
                    return parameter.Identifier.Text;
            if (Roslyn.IsStatic(at)) return null;
        }
        return null;
    }

    private static string FreeName(SyntaxNode function)
    {
        var member = function.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().First();
        return member.DescendantTokens().Any(t => t.IsKind(SyntaxKind.IdentifierToken) && t.Text == "rc") ? "resolving" : "rc";
    }

    private Conversion Lambda(AnonymousFunctionExpressionSyntax lambda)
    {
        var context = ContextOf(lambda);
        var discarded = draws && context == "_" && lambda is SimpleLambdaExpressionSyntax simple
            && !simple.Body.DescendantTokens().Any(token => token.ValueText == "_") ? simple.Parameter : null;
        if (discarded is not null) context = FreeName(lambda);
        if (lambda.AsyncKeyword != default)
        {
            if (context is null) return Refuse("an async lambda without a resolution");
            return new(context, discarded is null ? [] : [FileContext.Replace(discarded.Identifier, context)]);
        }
        if (lambda.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax { Parent: { } host } })
            return Refuse("a lambda no effect runs");
        var called = file.Model.GetSymbolInfo(host).Symbol as IMethodSymbol;
        var edits = new List<Edit>();
        var withContext = called is { Name: "WithContext" } && called.ContainingType.ToDisplayString() == EffectType;
        var isEffect = withContext
            || called is { MethodKind: MethodKind.Constructor } && called.ContainingType.ToDisplayString() == EffectType
            || called is { Name: "Inline" } && called.ContainingType.ToDisplayString() == "Majik.Core.Primitives.Fx";
        if (draws && called is not null)
        {
            var hostType = called.ContainingType.ToDisplayString();
            isEffect |= hostType == "Majik.Core.Abilities.LoyaltyAbility" && called.MethodKind == MethodKind.Constructor
                || hostType == "Majik.Core.Abilities.TargetedLoyalty" && called.Name == "CreateAsync";
        }
        if (!isEffect) return Refuse($"a {called?.ContainingType.Name}.{called?.Name} lambda");
        if (withContext) edits.Add(FileContext.Replace(((InvocationExpressionSyntax)host).Expression, "new Effect"));
        if (lambda is ParenthesizedLambdaExpressionSyntax { ParameterList: { Parameters.Count: 0 } none })
        {
            context = FreeName(lambda);
            edits.Add(FileContext.Replace(none, "async " + context));
        }
        else
        {
            if (!withContext && Returns(lambda.Body) is { } returns)
            {
                if (returns.Refused is { } why) return Refuse(why);
                edits.AddRange(returns.Edits);
            }
            if (discarded is not null)
                edits.Add(FileContext.Replace(discarded.Identifier, "async " + context));
            else
                edits.Add(new(new TextSpan(lambda.SpanStart, 0), "async "));
        }
        return new(context, edits);
    }

    // A function that returned a finished task now only returns; a task it passed on is awaited.
    private static Conversion? Returns(SyntaxNode body)
    {
        if (body is not BlockSyntax block) return null;
        var edits = new List<Edit>();
        foreach (var back in block.DescendantNodes(n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                     .OfType<ReturnStatementSyntax>())
        {
            var finished = back.Expression?.ToString() is "ValueTask.CompletedTask" or "default" or "Task.CompletedTask"
                or "System.Threading.Tasks.ValueTask.CompletedTask" or "System.Threading.Tasks.Task.CompletedTask";
            var last = block.Statements[^1] == back;
            if (finished && last)
                edits.Add(new(TextSpan.FromBounds(back.FullSpan.Start, back.FullSpan.End),
                    back.GetLeadingTrivia().Any(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)) ? back.GetLeadingTrivia().ToFullString() : ""));
            else if (finished) edits.Add(FileContext.Replace(back, "return;"));
            else if (last && back.Expression is { } task)
                edits.Add(FileContext.Replace(back, $"await {task}.ConfigureAwait(false);"));
            else return Refuse("returns a task from the middle");
        }
        return new(null, edits);
    }

    private Conversion Method(SyntaxNode function)
    {
        var symbol = (IMethodSymbol)file.Model.GetDeclaredSymbol(function)!;
        var (identifier, type, list, modifiers) = function switch
        {
            MethodDeclarationSyntax m => (m.Identifier, m.ReturnType, m.ParameterList, m.Modifiers),
            LocalFunctionStatementSyntax l => (l.Identifier, l.ReturnType, l.ParameterList, l.Modifiers),
            _ => throw new InvalidOperationException(),
        };
        var context = ContextOf(function);
        var wasAsync = modifiers.Any(SyntaxKind.AsyncKeyword);
        if (wasAsync && context is not null) return new(context, []);
        var isLocal = function is LocalFunctionStatementSyntax;
        if (!isLocal && symbol.DeclaredAccessibility != Accessibility.Private)
            return Refuse("in a method other files can call");
        if (!isLocal && symbol.ContainingType.DeclaringSyntaxReferences.Length != 1) return Refuse("in a partial type");
        if (symbol.ExplicitInterfaceImplementations.Length != 0) return Refuse("implements an interface");
        if (symbol.Parameters.Any(p => p.RefKind != RefKind.None)) return Refuse("a ref or out parameter");
        var taskLike = symbol.ReturnType.Name is "Task" or "ValueTask";
        if (taskLike && !wasAsync && !draws) return Refuse("a method that returns a task without awaiting");
        if (function.DescendantNodes().OfType<YieldStatementSyntax>().Any()) return Refuse("an iterator");

        var edits = new List<Edit>();
        var required = symbol.Parameters.TakeWhile(p => !p.IsOptional && !p.IsParams).Count();
        var addContext = context is null;
        if (addContext)
        {
            context = FreeName(function);
            edits.Add(required == 0
                ? new(new TextSpan(list.OpenParenToken.Span.End, 0), $"ResolutionContext {context}" + (list.Parameters.Count == 0 ? "" : ", "))
                : new(new TextSpan(list.Parameters[required - 1].Span.End, 0), $", ResolutionContext {context}"));
        }
        var name = identifier.Text;
        if (!wasAsync)
        {
            if (taskLike)
            {
                var body = function switch
                {
                    MethodDeclarationSyntax method => method.Body,
                    LocalFunctionStatementSyntax local => local.Body,
                    _ => null,
                };
                if (body is null) return Refuse("an expression-bodied method that already returns a task");
                if (Returns(body) is { } returns)
                {
                    if (returns.Refused is { } why) return Refuse(why);
                    edits.AddRange(returns.Edits);
                }
            }
            var result = taskLike ? type.ToString() : symbol.ReturnsVoid ? "ValueTask" : $"ValueTask<{type}>";
            edits.Add(FileContext.Replace(type, "async " + result));
            if (!taskLike && !name.EndsWith("Async", StringComparison.Ordinal)
                && !symbol.ContainingType.GetMembers(name + "Async").Any()
                && symbol.ContainingType.GetMembers(name).Length == 1) name += "Async";
            if (name != identifier.Text) edits.Add(FileContext.Replace(identifier, name));
        }

        foreach (var token in file.Root.DescendantTokens(descendIntoTrivia: true))
        {
            if (!token.IsKind(SyntaxKind.IdentifierToken) || token.Text != identifier.Text || token == identifier) continue;
            if (token.Parent is not SimpleNameSyntax used) continue;
            var target = file.Model.GetSymbolInfo(used);
            if (!SymbolEqualityComparer.Default.Equals((target.Symbol ?? target.CandidateSymbols.FirstOrDefault())?.OriginalDefinition, symbol)) continue;
            if (used.FirstAncestorOrSelf<CrefSyntax>() is { } cref)
            {
                if (cref is NameMemberCrefSyntax { Parameters: not null }) return Refuse("a doc comment names its signature");
                if (name != token.Text) edits.Add(FileContext.Replace(token, name));
                continue;
            }
            var callee = used.Parent is MemberAccessExpressionSyntax member && member.Name == used ? (ExpressionSyntax)member : used;
            if (callee.Parent is not InvocationExpressionSyntax call || call.Expression != callee)
            {
                if (draws && taskLike && !addContext) continue;
                return Refuse("used as a method group");
            }
            if (Enclosing(call) is not { } caller) return Refuse("called outside a method");
            // A method that was awaited already only needs the resolution from its caller.
            var outer = (wasAsync || taskLike) && ContextOf(caller) is { } given ? new Conversion(given, []) : Convert(caller);
            if (outer.Refused is { } why) return Refuse("caller: " + why);
            edits.AddRange(outer.Edits);
            if (wasAsync || taskLike)
            {
                if (!addContext) continue;
                var place = required == 0 ? call.ArgumentList.OpenParenToken.Span.End : call.ArgumentList.Arguments[required - 1].Span.End;
                edits.Add(new(new TextSpan(place, 0), required == 0 ? outer.Context! + (call.ArgumentList.Arguments.Count == 0 ? "" : ", ") : ", " + outer.Context));
                continue;
            }
            if (AwaitCall(call, name, addContext ? outer.Context : null, required) is not { } awaited)
                return Refuse("called with named arguments");
            edits.AddRange(awaited);
        }
        return new(context, edits.Distinct().ToArray());
    }
}

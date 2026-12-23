using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>
/// #5274 — "you" in a triggered ability is its controller as it resolves
/// (CR 109.5, 603.3a), which the resolution already carries
/// (<c>rc.Controller</c>, <c>rc.You(card)</c>). A card factory that reads it as
/// <c>card.Controller ?? owner</c> gets the owner the card was built for as soon
/// as the card has left the battlefield (CR 603.10a, 400.3), and the owner is
/// the wrong player when another player controlled the card.
///
/// <para><b>Finds</b> the expression <c>S.Controller ?? &lt;a Player&gt;</c>, where
/// <c>S</c> is the symbol passed as <c>source</c> to a
/// <c>new TriggeredAbility(...)</c>, in what the ability's <c>effects:</c> run:
/// the argument itself, the initializer of a local it names (the usual
/// <c>var effect = new Effect(...)</c>), a local function it names, and a
/// private method of the same file it calls with <c>S</c> (only when every call
/// of that method passes the source of an ability: a method that is also called
/// with a target reads "its controller", not "you"). Another card's controller
/// is never a site.</para>
///
/// <para>A method of the file that is not private is followed too.
/// A <c>TriggeredAbility</c>'s <c>interveningIf:</c> is read as well (CR 603.4).</para>
///
/// <para><b>Rewrites</b> it to <c>rc.You(S)</c>, reading <c>rc</c> from the
/// nearest enclosing lambda, local function or method that takes a
/// <c>ResolutionContext</c>. When the effect body is a plain
/// <c>new Effect(label, () =&gt; ...)</c> it takes the context by becoming
/// <c>Effect.WithContext(label, rc =&gt; ...)</c> (sites that share a lambda
/// share the conversion).</para>
///
/// <para><c>ability!.Controller</c> in an activated ability's effects is reported: the held ability is
/// the one built for the owner, not the one that resolves.</para>
///
/// <para><b>Leaves</b>, and reports with the reason, what it cannot do with no
/// judgement: a read outside any effect body (built, not resolved), a lambda
/// that is not a plain <c>new Effect(label, () =&gt; ...)</c>, an async lambda, a
/// method with no context that other code calls, a static function, a name it
/// cannot make fresh.</para>
/// </summary>
public sealed class YouFromResolution : Rewrite
{
    public override string Name => "you-from-resolution";

    public override string Description =>
        "in a TriggeredAbility's effects, `source.Controller ?? player` becomes `rc.You(source)` (#5274; CR 109.5, 603.3a)";

    /// <summary>A site it cannot rewrite is still a wrong read: <c>--check</c> fails on it (#6956).</summary>
    public override bool SkipsFailCheck => true;

    public override bool MayApplyTo(string text) =>
        text.Contains("Ability", StringComparison.Ordinal) && text.Contains(".Controller", StringComparison.Ordinal);

    /// <summary>A piece of code the ability's effects run, and which symbols in it stand for the ability's source.</summary>
    private sealed record Reach(SyntaxNode Node, SyntaxNode Boundary, HashSet<ISymbol> Sources, MethodDeclarationSyntax? Method);

    public override void Visit(FileContext file)
    {
        var handled = new HashSet<TextSpan>();
        var model = file.Model;

        // Every private method of the file: which parameter the ability's source is passed to, by which calls.
        var passes = new Dictionary<IMethodSymbol, Dictionary<IParameterSymbol, HashSet<InvocationExpressionSyntax>>>(SymbolEqualityComparer.Default);
        var methodReads = new List<(IMethodSymbol Method, IParameterSymbol Parameter, MethodDeclarationSyntax Syntax)>();

        foreach (var creation in file.Root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
        {
            if (creation.ArgumentList is not { } args) continue;
            var made = AbilityTypes.FirstOrDefault(name => IsOrDerives(model.GetTypeInfo(creation).Type, name));
            if (made is null) continue;
            // A loyalty ability takes what it does in third place: a list of effects or one body.
            var given3 = made == "LoyaltyAbility" && args.Arguments.Count > 2 && args.Arguments[2].NameColon is null ? args.Arguments[2] : null;
            // A card's own ability class (`class ClawsOfGixAbility : ActivatedAbility`) names its effect as it likes.
            var bodies = (Roslyn.NamedArgument(args, "effects") ?? Roslyn.NamedArgument(args, "effect") ?? given3) is { } named3
                ? [named3.Expression]
                : args.Arguments.Select(a => a.Expression).Where(e => model.GetTypeInfo(e).Type is { } type && IsEffect(type)).ToList();
            if (bodies.Count == 0) continue;
            var sourceArg = Roslyn.NamedArgument(args, "source") ?? args.Arguments.FirstOrDefault(a => a.NameColon is null);
            if (sourceArg is null) continue;
            if (sourceArg.Expression is not IdentifierNameSyntax sourceName || model.GetSymbolInfo(sourceName).Symbol is not { } sourceSymbol)
            {
                if (bodies.Any(e => e.ToString().Contains(".Controller ??", StringComparison.Ordinal)))
                    file.Skipped(creation, "the ability's source argument is not a plain name");
                continue;
            }

            // Phase 1: what the ability's effects run, and what its intervening "if" reads.
            var reaches = new List<Reach>();
            var work = new Stack<Reach>();
            var same = SameObject(file, creation, sourceSymbol);
            foreach (var effects in bodies) work.Push(new Reach(effects, effects.Parent!, same, null));
            var condition = made == "TriggeredAbility" ? Roslyn.NamedArgument(args, "interveningIf") : null;
            if (condition is not null) work.Push(new Reach(condition.Expression, condition, same, null));
            while (work.Count > 0)
            {
                var reach = work.Pop();
                if (reaches.Any(r => r.Node == reach.Node)) continue;
                reaches.Add(reach);
                foreach (var name in reach.Node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                {
                    switch (model.GetSymbolInfo(name).Symbol)
                    {
                        case ILocalSymbol { DeclaringSyntaxReferences: [var declaration] } named
                            when declaration.GetSyntax() is VariableDeclaratorSyntax declarator && declarator.SyntaxTree == file.Tree:
                            if (declarator.Initializer is { } init) work.Push(new Reach(init.Value, init, reach.Sources, reach.Method));
                            // `Effect effect; if (..) effect = new Effect(..);` - each value it is given.
                            if (!IsEffect(((ILocalSymbol)named).Type)) break;
                            foreach (var given in declarator.Ancestors().OfType<MemberDeclarationSyntax>().First()
                                         .DescendantNodes().OfType<AssignmentExpressionSyntax>()
                                         .Where(a => SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(a.Left).Symbol, named)))
                                work.Push(new Reach(given.Right, given, reach.Sources, reach.Method));
                            break;
                        case IMethodSymbol { MethodKind: MethodKind.LocalFunction, DeclaringSyntaxReferences: [var local] }
                            when local.GetSyntax() is LocalFunctionStatementSyntax fn && fn.SyntaxTree == file.Tree:
                            work.Push(new Reach(fn, fn.Parent!, reach.Sources, reach.Method));
                            break;
                    }
                }
                foreach (var call in reach.Node.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
                {
                    if (model.GetSymbolInfo(call).Symbol is not IMethodSymbol { MethodKind: MethodKind.Ordinary } callee
                        || callee.DeclaringSyntaxReferences is not [var reference]
                        || reference.GetSyntax() is not MethodDeclarationSyntax declared || declared.SyntaxTree != file.Tree) continue;
                    var given = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
                    foreach (var argument in call.ArgumentList.Arguments)
                    {
                        if (argument.Expression is not IdentifierNameSyntax passed
                            || model.GetSymbolInfo(passed).Symbol is not { } passedSymbol || !reach.Sources.Contains(passedSymbol)) continue;
                        var parameter = ParameterOf(callee, call, argument);
                        if (parameter is null) continue;
                        given.Add(parameter);
                        if (!passes.TryGetValue(callee, out var byParameter)) passes[callee] = byParameter = new(SymbolEqualityComparer.Default);
                        if (!byParameter.TryGetValue(parameter, out var calls)) byParameter[parameter] = calls = [];
                        calls.Add(call);
                    }
                    if (given.Count > 0) work.Push(new Reach(declared, declared.Parent!, given, declared));
                }
            }

            // Phase 2: a piece inside another is read with the one around it (its lambdas are in scope there).
            var roots = reaches.Where(r => !reaches.Any(o => o != r && o.Node.Span.Contains(r.Node.Span) && o.Node.Span != r.Node.Span)).ToList();

            // Phase 3: what they read of the source.
            foreach (var reach in roots)
            {
                if (made == "ActivatedAbility") AsBuilt(file, reach.Node, handled);
                foreach (var read in reach.Node.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>().Where(b => b.IsKind(SyntaxKind.CoalesceExpression)))
                {
                    if (read.Left is not MemberAccessExpressionSyntax { Name.Identifier.Text: "Controller" } controller) continue;
                    if (controller.Expression is not IdentifierNameSyntax receiver) continue;
                    if (model.GetSymbolInfo(receiver).Symbol is not { } symbol || !reach.Sources.Contains(symbol)) continue;
                    if (!Roslyn.IsCardType(model.GetTypeInfo(controller.Expression).Type)) continue;
                    if (!Roslyn.IsType(model.GetTypeInfo(read.Right).Type, "Majik.Core.Players", "Player")) continue;
                    if (!handled.Add(read.Span)) continue;
                    if (reach.Method is { } method && model.GetDeclaredSymbol(method) is { } declared)
                        methodReads.Add((declared, (IParameterSymbol)symbol, method));
                    if (condition is not null && ReadByTheCondition(file, condition, reach.Node, read)) continue;
                    Handle(file, reach.Boundary, read, receiver);
                }
            }
            foreach (var reach in roots.Where(r => condition is null || !condition.Span.Contains(r.Node.Span)))
                OtherReads(file, reach, handled);
        }

        // A method's read stands only when every use of the method gives it an ability's source.
        foreach (var (method, parameter, syntax) in methodReads.DistinctBy(m => m.Method, SymbolEqualityComparer.Default))
        {
            var calls = passes[method][parameter];
            var all = file.Root.DescendantNodes().OfType<IdentifierNameSyntax>()
                .Where(n => n.Identifier.ValueText == method.Name && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(n).Symbol, method))
                .ToList();
            var invoked = all.Count(n => n.Parent is InvocationExpressionSyntax inv && inv.Expression == n && calls.Contains(inv));
            if (all.Count != invoked) file.Retract(syntax, $"{method.Name} is also called with something other than an ability's source");
        }
    }

    /// <summary>
    /// CR 603.4 — an intervening "if" is about the ability's controller each time it is checked, and it
    /// has no resolution: <c>interveningIf: () =&gt; ..</c> becomes <c>interveningIfFor: fired =&gt; ..</c>,
    /// which reads <c>fired.Controller</c>. True when the read belongs to the condition.
    /// </summary>
    private static bool ReadByTheCondition(FileContext file, ArgumentSyntax condition, SyntaxNode reached, BinaryExpressionSyntax read)
    {
        var written = condition.Expression is ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 0 } l ? l : null;
        if (written is null || !written.Span.Contains(read.Span))
        {
            if (!condition.Expression.Span.Contains(reached.Span) && !ReachedOnlyByTheCondition(file, condition, reached)) return false;
            file.Skipped(read, "an intervening \"if\" reads it through a call: give it the ability's controller (interveningIfFor)");
            return true;
        }
        if (FreshName(condition, "fired", "firing") is not { } fired)
        {
            file.Skipped(read, "fired and firing are both taken in this member");
            return true;
        }
        file.Rewritten(read, $"{fired}.Controller, and the condition asks the ability (interveningIfFor)",
            FileContext.Replace(read, $"{fired}.Controller"),
            FileContext.Replace(condition.NameColon!.Name, "interveningIfFor"),
            FileContext.Replace(written.ParameterList, fired));
        return true;
    }

    /// <summary>A local function or method the condition names: not part of any effect.</summary>
    private static bool ReachedOnlyByTheCondition(FileContext file, ArgumentSyntax condition, SyntaxNode reached) =>
        reached is LocalFunctionStatementSyntax or MethodDeclarationSyntax
        && condition.Expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
            .Any(n => file.Model.GetSymbolInfo(n).Symbol is IMethodSymbol { DeclaringSyntaxReferences: [var at] } && at.GetSyntax() == reached);

    /// <summary>
    /// The source's controller by another spelling: with a cast, <c>!</c> or <c>?.</c>, with no fallback, or of the
    /// resolution's <c>Source</c>, which is the same permanent. Each reads the wrong player once a stolen source has left.
    /// </summary>
    private static void OtherReads(FileContext file, Reach reach, HashSet<TextSpan> handled)
    {
        foreach (var name in reach.Node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Where(n => n.Identifier.Text == "Controller"))
        {
            var receiver = name.Parent switch
            {
                MemberAccessExpressionSyntax member when member.Name == name => member.Expression,
                MemberBindingExpressionSyntax { Parent: ConditionalAccessExpressionSyntax conditional } => conditional.Expression,
                _ => null,
            };
            if (receiver is null || handled.Any(h => h.Contains(name.Span)) || !IsTheSource(file, receiver, reach.Sources)
                || IsNotYou(file, name, reach.Node)) continue;
            handled.Add(name.Span);
            file.Skipped(name, "the source's controller now, who is not \"you\" once a stolen source has left: read the resolution's");
        }
    }

    /// <summary>
    /// What the read is not "you" for: the fallback behind another player (<c>rc.Controller ?? source.Controller</c>,
    /// <c>source.Owner ?? source.Controller</c>) or of <c>YouOf</c>; who a keyword is built for; and the function a
    /// static ability's <c>..Lifecycle</c> asks each time, whose "you" is the present controller (CR 109.5).
    /// </summary>
    private static bool IsNotYou(FileContext file, SyntaxNode read, SyntaxNode effects)
    {
        foreach (var at in read.AncestorsAndSelf().TakeWhile(a => a != effects))
        {
            switch (at.Parent)
            {
                case BinaryExpressionSyntax either when either.IsKind(SyntaxKind.CoalesceExpression) && either.Right.Span.Contains(at.Span):
                case ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "YouOf" } } }:
                case ArgumentSyntax { NameColon.Name.Identifier.Text: "controller", Parent.Parent: BaseObjectCreationExpressionSyntax keyword }
                    when file.Model.GetTypeInfo(keyword).Type?.Name == "KeywordAbility":
                case ArgumentSyntax { Expression: AnonymousFunctionExpressionSyntax, Parent.Parent: BaseObjectCreationExpressionSyntax lifecycle }
                    when file.Model.GetTypeInfo(lifecycle).Type?.Name.EndsWith("Lifecycle", StringComparison.Ordinal) == true:
                    return true;
            }
        }
        return false;
    }

    private static bool IsTheSource(FileContext file, ExpressionSyntax receiver, HashSet<ISymbol> sources) => receiver switch
    {
        ParenthesizedExpressionSyntax inner => IsTheSource(file, inner.Expression, sources),
        PostfixUnaryExpressionSyntax bang => IsTheSource(file, bang.Operand, sources),
        CastExpressionSyntax cast => IsTheSource(file, cast.Expression, sources),
        BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AsExpression) => IsTheSource(file, binary.Left, sources),
        BinaryExpressionSyntax either when either.IsKind(SyntaxKind.CoalesceExpression) =>
            IsTheSource(file, either.Left, sources) || IsTheSource(file, either.Right, sources),
        MemberAccessExpressionSyntax { Name.Identifier.Text: "Source" } of =>
            Roslyn.IsType(file.Model.GetTypeInfo(of.Expression).Type, "Majik.Core.Abilities", "ResolutionContext"),
        IdentifierNameSyntax name => file.Model.GetSymbolInfo(name).Symbol is { } symbol && sources.Contains(symbol),
        _ => false,
    };

    /// <summary>
    /// <c>ability!.Controller</c> in the effects of an activated ability: the ability the closure holds is the one
    /// the card was built with, for its owner. What resolves is another object, controlled by who activated it (CR 113.8).
    /// </summary>
    private static void AsBuilt(FileContext file, SyntaxNode effects, HashSet<TextSpan> handled)
    {
        foreach (var read in effects.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>().Where(m => m.Name.Identifier.Text == "Controller"))
        {
            var of = read.Expression;
            while (of is PostfixUnaryExpressionSyntax or ParenthesizedExpressionSyntax)
                of = of is PostfixUnaryExpressionSyntax bang ? bang.Operand : ((ParenthesizedExpressionSyntax)of).Expression;
            if (of is IdentifierNameSyntax && Roslyn.IsType(file.Model.GetTypeInfo(of).Type, "Majik.Core.Abilities", "ActivatedAbility")
                && handled.Add(read.Span))
                file.Skipped(read, "the ability as it was built, whose controller is the card's owner: read the resolution's");
        }
    }

    /// <summary>An effect, or a list of them: not the ability that holds them, whose condition reads at another time.</summary>
    private static bool IsEffect(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => IsEffect(array.ElementType),
        _ => type.AllInterfaces.Append(type).Any(t => t.Name == "IEffect"),
    };

    /// <summary>The ability or a card's own class of it. Not a delayed trigger: its <c>source:</c> is the object it acts
    /// on, whose controller is not "you"; what it reads of the card is seen from the ability that creates it.</summary>
    private static bool IsOrDerives(ITypeSymbol? type, string name)
    {
        for (; type is not null && type.Name != "DelayedTriggeredAbility"; type = type.BaseType)
            if (Roslyn.IsType(type, "Majik.Core.Abilities", name)) return true;
        return false;
    }

    private static readonly string[] AbilityTypes = ["TriggeredAbility", "ActivatedAbility", "LoyaltyAbility"];

    /// <summary>The source and every local of the member that only gives it another name
    /// (<c>Permanent abilitySource = card;</c>), never assigned again.</summary>
    private static HashSet<ISymbol> SameObject(FileContext file, SyntaxNode creation, ISymbol source)
    {
        var member = creation.Ancestors().OfType<MemberDeclarationSyntax>().First();
        var assigned = member.DescendantNodes().OfType<AssignmentExpressionSyntax>()
            .Select(a => file.Model.GetSymbolInfo(a.Left).Symbol).OfType<ISymbol>().ToHashSet(SymbolEqualityComparer.Default);
        var names = member.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Select(d => (Local: file.Model.GetDeclaredSymbol(d), Of: Named(file, d.Initializer?.Value)))
            .Where(d => d.Local is not null && d.Of is not null && !assigned.Contains(d.Local) && !assigned.Contains(d.Of)).ToList();
        var same = new HashSet<ISymbol>(SymbolEqualityComparer.Default) { source };
        while (names.Any(d => same.Contains(d.Local!) != same.Contains(d.Of!)))
            foreach (var (local, of) in names)
                if (same.Contains(local!) || same.Contains(of!)) { same.Add(local!); same.Add(of!); }
        return same;
    }

    private static ISymbol? Named(FileContext file, ExpressionSyntax? value) => value switch
    {
        IdentifierNameSyntax name => file.Model.GetSymbolInfo(name).Symbol is ILocalSymbol or IParameterSymbol ? file.Model.GetSymbolInfo(name).Symbol : null,
        CastExpressionSyntax cast => Named(file, cast.Expression),
        ParenthesizedExpressionSyntax inner => Named(file, inner.Expression),
        _ => null,
    };

    private static IParameterSymbol? ParameterOf(IMethodSymbol method, InvocationExpressionSyntax call, ArgumentSyntax argument)
    {
        if (argument.NameColon is { } named) return method.Parameters.FirstOrDefault(p => p.Name == named.Name.Identifier.Text);
        var index = call.ArgumentList.Arguments.IndexOf(argument);
        return index >= 0 && index < method.Parameters.Length ? method.Parameters[index] : null;
    }

    /// <summary>The argument of a parameter named <c>fallback..</c> (<c>ProliferateEffect</c>'s
    /// <c>fallbackController</c>): the callee reads it only when there is no resolution.</summary>
    private static bool OnlyAFallback(FileContext file, BinaryExpressionSyntax read) =>
        read.Parent is ParenthesizedLambdaExpressionSyntax { Parent: ArgumentSyntax { Parent: ArgumentListSyntax list } argument } lambda
        && lambda.Body == read && list.Parent is BaseObjectCreationExpressionSyntax creation
        && file.Model.GetSymbolInfo(creation).Symbol is IMethodSymbol constructor
        && list.Arguments.IndexOf(argument) is var index && index >= 0 && index < constructor.Parameters.Length
        && constructor.Parameters[index].Name.StartsWith("fallback", StringComparison.Ordinal);

    /// <summary><c>var builtFor = source.Controller ?? ..;</c>: who an ability is built for (its
    /// <c>controller:</c>), which the ability replaces with the live controller. No "you" is read.</summary>
    private static bool BuiltFor(BinaryExpressionSyntax read) =>
        read.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Identifier.Text: "builtFor" } };

    private static void Handle(FileContext file, SyntaxNode boundary, BinaryExpressionSyntax read, IdentifierNameSyntax source)
    {
        if (OnlyAFallback(file, read) || BuiltFor(read)) return;
        // The functions between the read and what the ability runs, innermost first.
        var scopes = read.Ancestors().TakeWhile(a => a != boundary)
            .Where(a => a is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or MethodDeclarationSyntax).ToList();
        if (scopes.Count == 0)
        {
            file.Skipped(read, "read when the ability is built, not inside an effect body");
            return;
        }

        // A function that already takes the resolution context.
        for (var i = 0; i < scopes.Count; i++)
        {
            var parameter = ResolutionContextParameter(file, scopes[i]);
            if (parameter is null) continue;
            var name = parameter.Identifier.Text;
            if (scopes.Take(i).Any(inner => Roslyn.ParameterNames(inner).Contains(name)))
            {
                file.Skipped(read, $"an inner lambda hides '{name}'");
                return;
            }
            if (scopes.Take(i).Any(Roslyn.IsStatic))
            {
                file.Skipped(read, "a static function cannot read the resolution context");
                return;
            }
            if (name == "_")
            {
                // `_ => ...` names nothing: give the context a name, unless the body uses `_` itself (a discard).
                var body = scopes[i] switch { LambdaExpressionSyntax l => (SyntaxNode)l.Body, AnonymousMethodExpressionSyntax a => a.Block, _ => null };
                if (body is null || body.DescendantNodes().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.Text == "_"))
                {
                    file.Skipped(read, "the context parameter is a discard `_` the body also uses");
                    return;
                }
                var fresh = FreshName(read);
                if (fresh is null)
                {
                    file.Skipped(read, "rc, ctx and resolution are all taken in this member");
                    return;
                }
                file.Rewritten(read, $"{fresh}.You({source.Identifier.Text}), and the context `_` is named",
                    FileContext.Replace(read, $"{fresh}.You({source.Identifier.Text})"),
                    FileContext.Replace(parameter.Identifier, fresh));
                return;
            }
            file.Rewritten(read, $"{name}.You({source.Identifier.Text})", FileContext.Replace(read, $"{name}.You({source.Identifier.Text})"));
            return;
        }

        // Otherwise the outermost function must be the body of `new Effect(label, () => ...)`.
        if (scopes.Any(s => s is LocalFunctionStatementSyntax))
        {
            file.Skipped(read, "in a local function with no resolution context (it may run outside the effect)");
            return;
        }
        if (scopes.Any(s => s is MethodDeclarationSyntax))
        {
            file.Skipped(read, "in a method with no resolution context parameter");
            return;
        }
        var outer = scopes[^1];
        if (outer is not ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters.Count: 0 } lambda || lambda.AsyncKeyword != default)
        {
            file.Skipped(read, "the effect body is not a plain `() =>` lambda");
            return;
        }
        // `new LoyaltyAbility(source, n, () => ..)`: the same constructor takes a body with the context.
        if (lambda.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: BaseObjectCreationExpressionSyntax loyalty } }
            && Roslyn.IsType(file.Model.GetTypeInfo(loyalty).Type, "Majik.Core.Abilities", "LoyaltyAbility"))
        {
            if (FreshName(loyalty) is not { } taken) { file.Skipped(read, "rc, ctx and resolution are all taken in this member"); return; }
            file.Rewritten(read, $"{taken}.You({source.Identifier.Text}), and the loyalty ability's body takes the context",
                FileContext.Replace(read, $"{taken}.You({source.Identifier.Text})"),
                FileContext.Replace(lambda.ParameterList, taken));
            return;
        }
        if (lambda.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax { Parent: BaseObjectCreationExpressionSyntax effect } list }
            || list.Arguments.Count != 2 || list.Arguments[1] != lambda.Parent
            || file.Model.GetSymbolInfo(effect).Symbol is not IMethodSymbol { MethodKind: MethodKind.Constructor } ctor
            || !Roslyn.IsType(ctor.ContainingType, "Majik.Core.Abilities", "Effect")
            || ctor.Parameters is not [_, { Type.Name: "Action" }])
        {
            file.Skipped(read, "the effect body is not the second argument of `new Effect(label, () => ..)`");
            return;
        }
        if (effect is not ObjectCreationExpressionSyntax explicitNew)
        {
            file.Skipped(read, "`new(...)` with a target type: the type name is not written to rewrite");
            return;
        }

        var context = FreshName(effect);
        if (context is null)
        {
            file.Skipped(read, "rc, ctx and resolution are all taken in this member");
            return;
        }

        file.Rewritten(read, $"{context}.You({source.Identifier.Text}), and `new Effect(..., () =>` takes the context",
            FileContext.Replace(read, $"{context}.You({source.Identifier.Text})"),
            FileContext.Replace(TextSpan.FromBounds(explicitNew.NewKeyword.SpanStart, explicitNew.Type.Span.End), explicitNew.Type + ".WithContext"),
            FileContext.Replace(lambda.ParameterList, context));
    }

    /// <summary>rc, else ctx, else resolution: the first no identifier of the member uses; null when all are taken.</summary>
    private static string? FreshName(SyntaxNode at, params string[] names)
    {
        var member = at.Ancestors().OfType<MemberDeclarationSyntax>().First();
        var used = member.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText).ToHashSet();
        return (names.Length > 0 ? names : ["rc", "ctx", "resolution"]).FirstOrDefault(n => !used.Contains(n));
    }

    private static ParameterSyntax? ResolutionContextParameter(FileContext file, SyntaxNode function)
    {
        var parameters = function switch
        {
            SimpleLambdaExpressionSyntax s => [s.Parameter],
            ParenthesizedLambdaExpressionSyntax p => p.ParameterList.Parameters.ToList(),
            AnonymousMethodExpressionSyntax { ParameterList: { } l } => l.Parameters.ToList(),
            LocalFunctionStatementSyntax f => f.ParameterList.Parameters.ToList(),
            MethodDeclarationSyntax m => m.ParameterList.Parameters.ToList(),
            _ => [],
        };
        foreach (var p in parameters)
            if (file.Model.GetDeclaredSymbol(p) is IParameterSymbol { Type: var t } && Roslyn.IsType(t, "Majik.Core.Abilities", "ResolutionContext"))
                return p;
        return null;
    }
}

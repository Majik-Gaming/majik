using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Majik.Codemod.Rewrites;

/// <summary>
/// #5772 (step 3 of #3819) — a card factory's <c>IEventBus</c> parameter that is
/// provably dead is removed, with the arguments that fed it, everywhere.
///
/// <para><b>Dead</b> is proved, never guessed. A parameter of a method of a
/// factory class is dead when every use of it is one of: passing it to a method
/// of a factory class whose parameter is dead; the fallback of
/// <c>ResolvingGame.EventBus(rc, x)</c>, which becomes <c>null</c> (a game
/// always has its own bus there); a discard (<c>_ = x;</c>), which goes; or
/// the bus argument of <c>CyclingFactory</c>, <c>TypedCyclingFactory</c> or
/// <c>SagaBinder.Bind</c>, which is dropped (each finds the live bus itself).
/// A parameter with no use at all is dead. Anything else (a subscription, a
/// publish, a field, another type, a method group) keeps the parameter and is
/// reported with the reason.</para>
///
/// <para><b>Signatures.</b> When dropping the parameter would make two methods
/// alike and one of them only forwards to the other (the usual
/// <c>Create(owner) =&gt; Create(owner, eventBus: null)</c>), the forwarder is
/// deleted and the survivor takes its accessibility. A removal that would hand
/// a game a <c>Create</c> shape it did not call before (the dispatcher's
/// <c>Create(Player, ContinuousEffectsService)</c>, for one) is left alone,
/// because the card would change.</para>
///
/// <para><b>Two runs.</b> Call sites outside the engine (tests) bind against the
/// built engine, so run it over them first, then over <c>Majik.Core</c>: the
/// decision is always taken from the engine's sources.</para>
/// </summary>
public sealed class DropDeadEventBus : Rewrite
{
    public override string Name => "drop-dead-event-bus";

    public override string Description =>
        "removes a factory's IEventBus parameter where it is provably dead, and its arguments (#5772; #3819)";

    public override bool MayApplyTo(string text) =>
        text.Contains("Factory", StringComparison.Ordinal) || text.Contains("CardName(", StringComparison.Ordinal);

    private static readonly ConditionalWeakTable<Compilation, Plan> Plans = new();
    private static readonly Dictionary<string, Plan> EnginePlans = new(StringComparer.OrdinalIgnoreCase);

    // ---- the decision ------------------------------------------------------

    /// <summary>What the engine's sources say goes: parameters by method, forwarders, and the methods that stay.</summary>
    private sealed class Plan
    {
        /// <summary>Method id → ordinals of the parameters that go.</summary>
        public Dictionary<string, HashSet<int>> Removed { get; } = new(StringComparer.Ordinal);

        /// <summary>Forwarders deleted whole.</summary>
        public HashSet<string> Deleted { get; } = new(StringComparer.Ordinal);

        /// <summary>Survivors of a deletion that take the forwarder's accessibility.</summary>
        public Dictionary<string, Accessibility> Widened { get; } = new(StringComparer.Ordinal);

        /// <summary>Parameters kept: method id → ordinal → why.</summary>
        public Dictionary<string, Dictionary<int, string>> Kept { get; } = new(StringComparer.Ordinal);

        /// <summary>Method id → the parameter lists of the same-named methods of its class after the change.</summary>
        public Dictionary<string, List<(string Id, List<IParameterSymbol> Parameters)>> Overloads { get; } = new(StringComparer.Ordinal);
    }

    private static string Id(IMethodSymbol method) => method.OriginalDefinition.GetDocumentationCommentId() ?? method.ToDisplayString();

    private static Plan PlanFor(FileContext file)
    {
        var compilation = file.Model.Compilation;
        if (compilation.AssemblyName != "Majik.Core" && EngineRootOf(file.Tree.FilePath) is { } root)
        {
            if (!EnginePlans.TryGetValue(root, out var engine))
                EnginePlans[root] = engine = Decide(Runner.LoadCompilation(Path.Combine(root, "Majik.Core")));
            return engine;
        }
        return Plans.GetValue(compilation, Decide);
    }

    private static string? EngineRootOf(string path)
    {
        for (var dir = Path.GetDirectoryName(path); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            if (File.Exists(Path.Combine(dir, "Majik.sln")) && Directory.Exists(Path.Combine(dir, "Majik.Core")))
                return dir;
        return null;
    }

    private static bool IsBus(ITypeSymbol type) => Roslyn.IsOrImplements(type, "Majik.Core.Events", "IEventBus");

    private static bool IsFactory(INamedTypeSymbol type) =>
        type.ContainingNamespace?.ToDisplayString().StartsWith("Majik.Core.CardData", StringComparison.Ordinal) == true
        && (type.Name.EndsWith("Factory", StringComparison.Ordinal)
            || type.GetAttributes().Any(a => a.AttributeClass?.Name == "CardNameAttribute"));

    /// <summary>One use of a bus parameter: fine as it is, fine when another parameter is dead, or a reason to keep it.</summary>
    private sealed record Use(string? Forward, int Ordinal, string? Reason);

    private static Plan Decide(Compilation compilation)
    {
        var methods = new Dictionary<string, (IMethodSymbol Symbol, MethodDeclarationSyntax Syntax, SemanticModel Model)>(StringComparer.Ordinal);
        var uses = new Dictionary<(string Method, int Ordinal), List<Use>>();
        var groups = new HashSet<string>(StringComparer.Ordinal);

        foreach (var tree in compilation.SyntaxTrees)
        {
            var text = tree.GetText().ToString();
            if (!text.Contains("Factory", StringComparison.Ordinal) && !text.Contains("CardName(", StringComparison.Ordinal)) continue;
            SemanticModel? model = null;
            foreach (var declaration in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                model ??= compilation.GetSemanticModel(tree);
                if (model.GetDeclaredSymbol(declaration) is not { } symbol || !IsFactory(symbol.ContainingType)) continue;
                methods[Id(symbol)] = (symbol, declaration, model);
            }
        }

        // A method taken as a delegate keeps its signature.
        foreach (var tree in compilation.SyntaxTrees)
        {
            var text = tree.GetText().ToString();
            if (!text.Contains("Factory", StringComparison.Ordinal)) continue;
            var model = compilation.GetSemanticModel(tree);
            foreach (var name in tree.GetRoot().DescendantNodes().OfType<SimpleNameSyntax>())
            {
                ExpressionSyntax whole = name.Parent is MemberAccessExpressionSyntax m && m.Name == name ? m : name;
                if (whole.Parent is InvocationExpressionSyntax call && call.Expression == whole) continue;
                if (whole.Ancestors().OfType<InvocationExpressionSyntax>().Any(i => i.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" })) continue;
                var info = model.GetSymbolInfo(name);
                foreach (var candidate in info.Symbol is IMethodSymbol s ? [s] : info.CandidateSymbols.OfType<IMethodSymbol>())
                    if (methods.ContainsKey(Id(candidate))) groups.Add(Id(candidate));
            }
        }

        foreach (var (id, (symbol, declaration, model)) in methods)
        {
            foreach (var parameter in symbol.Parameters.Where(p => IsBus(p.Type)))
            {
                var found = uses[(id, parameter.Ordinal)] = [];
                if (symbol.IsVirtual || symbol.IsOverride || symbol.IsAbstract || symbol.MethodKind != MethodKind.Ordinary || Implements(symbol))
                    found.Add(new Use(null, 0, "the method implements a contract"));
                if (groups.Contains(id)) found.Add(new Use(null, 0, "the method is used as a delegate"));
                foreach (var name in declaration.DescendantNodes().OfType<IdentifierNameSyntax>())
                {
                    if (name.Identifier.Text != parameter.Name) continue;
                    if (!SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name).Symbol, parameter)) continue;
                    found.Add(Classify(model, name));
                }
            }
        }

        var plan = new Plan();
        var dead = uses.Keys.ToHashSet();
        var reasons = new Dictionary<(string, int), string>();
        void Keep((string, int) key, string reason)
        {
            if (dead.Remove(key)) reasons[key] = reason;
        }

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var key in dead.OrderBy(k => k.Method, StringComparer.Ordinal).ThenBy(k => k.Ordinal).ToList())
            {
                var why = uses[key].Select(u => u.Reason
                        ?? (u.Forward is { } f && !dead.Contains((f, u.Ordinal)) ? $"passed to {ShortName(f)}, which uses it" : null))
                    .FirstOrDefault(r => r is not null);
                if (why is null) continue;
                Keep(key, why);
                changed = true;
            }
            if (changed) continue;
            changed = SettleSignatures(plan, methods, dead, Keep);
        }

        // A deleted forwarder stays listed: its callers drop the argument.
        foreach (var key in dead)
        {
            if (!plan.Removed.TryGetValue(key.Method, out var set)) plan.Removed[key.Method] = set = [];
            set.Add(key.Ordinal);
        }
        foreach (var ((method, ordinal), reason) in reasons)
        {
            if (!plan.Kept.TryGetValue(method, out var map)) plan.Kept[method] = map = [];
            map[ordinal] = reason;
        }
        foreach (var (id, (symbol, _, _)) in methods)
        {
            plan.Overloads[id] = symbol.ContainingType.GetMembers(symbol.Name).OfType<IMethodSymbol>()
                .Where(m => !plan.Deleted.Contains(Id(m)))
                .Select(m => (Id(m), Remaining(m, plan.Removed)))
                .ToList();
        }
        return plan;
    }

    private static bool Implements(IMethodSymbol method) =>
        method.ContainingType.AllInterfaces.SelectMany(i => i.GetMembers().OfType<IMethodSymbol>())
            .Any(member => SymbolEqualityComparer.Default.Equals(method.ContainingType.FindImplementationForInterfaceMember(member), method));

    private static string ShortName(string id)
    {
        var head = id.Split('(')[0].Split('.');
        return head.Length < 2 ? id : $"{head[^2]}.{head[^1]}";
    }

    private static Use Classify(SemanticModel model, IdentifierNameSyntax name)
    {
        ExpressionSyntax expression = name;
        while (expression.Parent is ParenthesizedExpressionSyntax
               || expression.Parent is PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression })
            expression = (ExpressionSyntax)expression.Parent;

        if (IsDiscard(model, expression)) return new Use(null, 0, null);

        if (expression.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: { } call } list } argument)
        {
            if (call is InvocationExpressionSyntax invocation && model.GetSymbolInfo(invocation).Symbol is IMethodSymbol target)
            {
                if (ParameterOf(target, list, argument) is { } parameter)
                {
                    if (IsFallback(target) && parameter.Name == "built") return new Use(null, 0, null);
                    if (FindsTheBus(target) && IsBus(parameter.Type)) return new Use(null, 0, null);
                    // Another factory's too: it goes, or keeps this one, with the fixed point.
                    if (IsFactory(target.ContainingType) && IsBus(parameter.Type))
                        return new Use(Id(target), parameter.Ordinal, null);
                }
                return new Use(null, 0, $"passed to {target.ContainingType.Name}.{target.Name}");
            }
            var to = call switch
            {
                BaseObjectCreationExpressionSyntax creation => "new " + (model.GetTypeInfo(creation).Type?.Name ?? "?"),
                ConstructorInitializerSyntax => "a constructor",
                _ => "a call that does not bind",
            };
            return new Use(null, 0, $"passed to {to}");
        }

        return expression.Parent switch
        {
            ConditionalAccessExpressionSyntax { WhenNotNull: InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax b } } => new Use(null, 0, $"calls {b.Name.Identifier.Text} on it"),
            MemberAccessExpressionSyntax access when access.Expression == expression => new Use(null, 0, $"calls {access.Name.Identifier.Text} on it"),
            ConditionalAccessExpressionSyntax => new Use(null, 0, "reads it"),
            AssignmentExpressionSyntax or EqualsValueClauseSyntax => new Use(null, 0, "stores it"),
            _ => new Use(null, 0, "reads it"),
        };
    }

    private static bool IsFallback(IMethodSymbol m) => m.Name == "EventBus" && Roslyn.IsType(m.ContainingType, "Majik.Core.Abilities", "ResolvingGame");

    /// <summary>
    /// Methods of another class whose bus argument a game does without.
    /// Cycling and typecycling: the bus is only for a cost paid with none, and
    /// a game's is found then (CR 702.29e). <c>SagaBinder.Bind</c>: its bus
    /// reaches only the named chapter handlers, which do not read it (Fable of
    /// the Mirror-Breaker, The Restoration of Eiganjo) or read it as the
    /// fallback of <c>ResolvingGame.EventBus</c> (The Legend of Roku).
    /// </summary>
    private static bool FindsTheBus(IMethodSymbol m) =>
        m.Name is "Build" or "AddAbility"
            && (Roslyn.IsType(m.ContainingType, "Majik.Core.Keywords", "CyclingFactory")
                || Roslyn.IsType(m.ContainingType, "Majik.Core.Keywords", "TypedCyclingFactory"))
        || m.Name == "Bind" && Roslyn.IsType(m.ContainingType, "Majik.Core.CardData", "SagaBinder");

    /// <summary><c>_ = x;</c> — the statement only silences the unused parameter.</summary>
    private static bool IsDiscard(SemanticModel model, ExpressionSyntax expression) =>
        expression.Parent is AssignmentExpressionSyntax { Left: IdentifierNameSyntax left, Parent: ExpressionStatementSyntax { Parent: BlockSyntax } } assignment
        && assignment.Right == expression
        && model.GetSymbolInfo(left).Symbol is IDiscardSymbol;

    private static IParameterSymbol? ParameterOf(IMethodSymbol method, ArgumentListSyntax list, ArgumentSyntax argument)
    {
        if (argument.NameColon is { } named) return method.Parameters.FirstOrDefault(p => p.Name == named.Name.Identifier.Text);
        var index = list.Arguments.IndexOf(argument);
        return index >= 0 && index < method.Parameters.Length ? method.Parameters[index] : null;
    }

    private static List<IParameterSymbol> Remaining(IMethodSymbol method, IReadOnlyDictionary<string, HashSet<int>> removed) =>
        removed.TryGetValue(Id(method), out var gone)
            ? method.Parameters.Where(p => !gone.Contains(p.Ordinal)).ToList()
            : method.Parameters.ToList();

    /// <summary>
    /// Two methods of one class may not end with one signature, and no <c>Create</c> shape may appear that a game
    /// would newly call. True when a parameter was kept for it, so the fixed point runs again.
    /// </summary>
    private static bool SettleSignatures(
        Plan plan,
        Dictionary<string, (IMethodSymbol Symbol, MethodDeclarationSyntax Syntax, SemanticModel Model)> methods,
        HashSet<(string Method, int Ordinal)> dead,
        Action<(string, int), string> keep)
    {
        plan.Deleted.Clear();
        plan.Widened.Clear();
        var removed = dead.GroupBy(k => k.Method, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(k => k.Ordinal).ToHashSet(), StringComparer.Ordinal);
        var keptAny = false;
        void KeepAll(string method, string reason)
        {
            foreach (var ordinal in removed[method]) keep((method, ordinal), reason);
            keptAny = true;
        }

        var types = removed.Keys.Select(id => methods[id].Symbol.ContainingType)
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            .OrderBy(t => t.ToDisplayString(), StringComparer.Ordinal)
            .ToList();
        foreach (var type in types)
        {
            var members = type.GetMembers().OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary).ToList();

            foreach (var group in members.GroupBy(m => m.Name + "(" + string.Join(",", Remaining(m, removed).Select(p => p.RefKind + " " + p.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat))) + ")" + m.Arity, StringComparer.Ordinal))
            {
                var alike = group.ToList();
                var changed = alike.Where(m => removed.ContainsKey(Id(m))).ToList();
                if (alike.Count < 2 || changed.Count == 0) continue;
                var survivor = alike.FirstOrDefault(s => alike.All(f =>
                    SymbolEqualityComparer.Default.Equals(f, s) || Forwards(f, s, methods, removed)));
                if (survivor is null || !methods.ContainsKey(Id(survivor)))
                {
                    foreach (var m in changed) KeepAll(Id(m), $"dropping it would give {type.Name}.{m.Name} the signature of another overload that does not forward to it");
                    continue;
                }
                foreach (var forwarder in alike.Where(f => !SymbolEqualityComparer.Default.Equals(f, survivor)))
                {
                    plan.Deleted.Add(Id(forwarder));
                    var width = forwarder.DeclaredAccessibility;
                    if (width > survivor.DeclaredAccessibility
                        && (!plan.Widened.TryGetValue(Id(survivor), out var now) || width > now))
                        plan.Widened[Id(survivor)] = width;
                }
            }
            if (keptAny) continue;

            // A game calls Create(CardBuildContext) when there is one; otherwise a new shape is a new route.
            var creates = members.Where(m => m.Name == "Create" && m.DeclaredAccessibility == Accessibility.Public).ToList();
            if (creates.Any(m => m.Parameters is [var only] && only.Type.Name == "CardBuildContext")) continue;
            var before = Shapes(creates.Select(m => m.Parameters.ToList()));
            var after = Shapes(members.Where(m => m.Name == "Create" && !plan.Deleted.Contains(Id(m))
                    && (m.DeclaredAccessibility == Accessibility.Public || plan.Widened.ContainsKey(Id(m))))
                .Select(m => Remaining(m, removed)));
            var gained = after.Except(before).ToList();
            if (gained.Count == 0) continue;
            foreach (var m in members.Where(m => m.Name == "Create" && removed.ContainsKey(Id(m))))
                if (Shapes([Remaining(m, removed)]).Any(gained.Contains))
                    KeepAll(Id(m), $"dropping it would make a {gained[0]} a game would newly call");
        }
        return keptAny;
    }

    /// <summary>The <c>Create</c> shapes the generated dispatcher calls with live values.</summary>
    private static HashSet<string> Shapes(IEnumerable<List<IParameterSymbol>> creates)
    {
        var shapes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in creates.Where(p => p.Count >= 2))
        {
            if (p.Count == 2 && p[1].Type.Name == "ContinuousEffectsService") shapes.Add("Create(Player, ContinuousEffectsService)");
            if (p.Count == 2 && p[1].Type is IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_String }) shapes.Add("Create(Player, string[])");
            if (p[1].Type.SpecialType == SpecialType.System_String && p.Skip(2).All(x => x.HasExplicitDefaultValue)) shapes.Add("Create(Player, string)");
        }
        return shapes;
    }

    /// <summary>Whether <paramref name="forwarder"/> does nothing but call <paramref name="survivor"/> with what it was given.</summary>
    private static bool Forwards(
        IMethodSymbol forwarder,
        IMethodSymbol survivor,
        Dictionary<string, (IMethodSymbol Symbol, MethodDeclarationSyntax Syntax, SemanticModel Model)> methods,
        IReadOnlyDictionary<string, HashSet<int>> removed)
    {
        if (!methods.TryGetValue(Id(forwarder), out var f) || f.Syntax.AttributeLists.Count > 0) return false;
        var body = f.Syntax.ExpressionBody?.Expression
            ?? (f.Syntax.Body?.Statements is [ReturnStatementSyntax only] ? only.Expression : null);
        if (body is not InvocationExpressionSyntax call
            || f.Model.GetSymbolInfo(call).Symbol is not IMethodSymbol target
            || !SymbolEqualityComparer.Default.Equals(target, survivor))
            return false;

        var mine = Remaining(forwarder, removed);
        var theirs = Remaining(survivor, removed);
        if (mine.Count != theirs.Count || mine.Where((p, i) => p.Name != theirs[i].Name).Any()) return false;

        var given = new HashSet<int>();
        foreach (var argument in call.ArgumentList.Arguments)
        {
            if (ParameterOf(survivor, call.ArgumentList, argument) is not { } parameter) return false;
            var index = theirs.IndexOf(parameter);
            if (index < 0)
            {
                if (!Harmless(argument.Expression)) return false;
                continue;
            }
            if (f.Model.GetSymbolInfo(argument.Expression).Symbol is not IParameterSymbol passed
                || !SymbolEqualityComparer.Default.Equals(passed, mine[index]))
                return false;
            given.Add(index);
        }
        return given.Count == theirs.Count;
    }

    /// <summary>An argument whose evaluation does nothing, so it may go with its parameter.</summary>
    private static bool Harmless(ExpressionSyntax expression) => expression switch
    {
        LiteralExpressionSyntax or IdentifierNameSyntax or DefaultExpressionSyntax or ThisExpressionSyntax => true,
        MemberAccessExpressionSyntax m => Harmless(m.Expression) || m.Expression is PredefinedTypeSyntax or QualifiedNameSyntax,
        ConditionalAccessExpressionSyntax c => Harmless(c.Expression) && !c.WhenNotNull.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(),
        PostfixUnaryExpressionSyntax p when p.IsKind(SyntaxKind.SuppressNullableWarningExpression) => Harmless(p.Operand),
        ParenthesizedExpressionSyntax p => Harmless(p.Expression),
        CastExpressionSyntax c => Harmless(c.Expression),
        BinaryExpressionSyntax b => Harmless(b.Left) && Harmless(b.Right),
        ConditionalExpressionSyntax c => Harmless(c.Condition) && Harmless(c.WhenTrue) && Harmless(c.WhenFalse),
        ObjectCreationExpressionSyntax { Initializer: null } o => o.ArgumentList?.Arguments.All(a => Harmless(a.Expression)) != false,
        ImplicitObjectCreationExpressionSyntax { Initializer: null } o => o.ArgumentList.Arguments.All(a => Harmless(a.Expression)),
        InvocationExpressionSyntax i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "EventBus", Expression: IdentifierNameSyntax { Identifier.Text: "ResolvingGame" } },
        _ => false,
    };

    // ---- the edits ---------------------------------------------------------

    public override void Visit(FileContext file)
    {
        var plan = PlanFor(file);
        var model = file.Model;
        var root = file.Root;
        // Text that goes: nothing inside it is edited again.
        var gone = new List<TextSpan>();
        bool Gone(SyntaxNode node) => gone.Any(s => s.Contains(node.Span));

        foreach (var declaration in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            if (model.GetDeclaredSymbol(declaration) is not { } symbol) continue;
            var id = Id(symbol);
            if (plan.Deleted.Contains(id))
            {
                var span = DeletionSpan(declaration);
                gone.Add(span);
                file.Rewritten(declaration, "forwarder deleted", FileContext.Replace(span, ""));
                continue;
            }
            if (plan.Kept.TryGetValue(id, out var kept))
                foreach (var (ordinal, reason) in kept.OrderBy(k => k.Key))
                    file.Skipped(declaration.ParameterList.Parameters[ordinal], $"{symbol.ContainingType.Name}.{symbol.Name}: {reason}");

            var removed = plan.Removed.GetValueOrDefault(id);
            var edits = new List<Edit>();
            if (removed is not null)
            {
                var indices = removed.Order().ToList();
                edits.AddRange(Drop(declaration.ParameterList.Parameters.Cast<SyntaxNode>().ToList(), indices));
                edits.AddRange(DocEdits(declaration, indices.Select(i => symbol.Parameters[i].Name).ToHashSet(StringComparer.Ordinal)));
            }
            if (plan.Widened.TryGetValue(id, out var width))
                edits.AddRange(Widen(declaration, width));
            if (edits.Count > 0) file.Rewritten(declaration, "parameter dropped", [.. edits]);
        }

        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (Gone(invocation)) continue;
            var info = model.GetSymbolInfo(invocation);
            if (info.Symbol is not IMethodSymbol target)
            {
                if (info.CandidateSymbols.OfType<IMethodSymbol>().Any(c => plan.Removed.ContainsKey(Id(c))))
                    file.Skipped(invocation, "a call of a changed method that does not bind");
                continue;
            }
            if (!plan.Removed.TryGetValue(Id(target), out var removed)) continue;

            var arguments = invocation.ArgumentList.Arguments;
            var drop = new List<int>();
            var harmful = false;
            for (var i = 0; i < arguments.Count; i++)
            {
                if (ParameterOf(target, invocation.ArgumentList, arguments[i]) is not { } parameter || !removed.Contains(parameter.Ordinal)) continue;
                harmful |= !Harmless(arguments[i].Expression);
                drop.Add(i);
            }
            if (drop.Count == 0) continue;
            if (harmful)
            {
                file.Skipped(invocation, "the dropped argument is a call: move it out of the call by hand");
                continue;
            }
            if (Rebinds(plan, target, arguments.Count - drop.Count))
            {
                file.Skipped(invocation, "without the argument the call would bind to another overload");
                continue;
            }
            gone.AddRange(drop.Select(i => arguments[i].Span));
            file.Rewritten(invocation, "argument dropped", [.. Drop(arguments.Cast<SyntaxNode>().ToList(), drop)]);
        }

        // What is left of a dead parameter inside its method: the resolving game's fallback and the cycling bus.
        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (Gone(invocation) || model.GetSymbolInfo(invocation).Symbol is not IMethodSymbol target) continue;
            if (!IsFallback(target) && !FindsTheBus(target)) continue;
            var arguments = invocation.ArgumentList.Arguments;
            for (var i = 0; i < arguments.Count; i++)
            {
                if (Gone(arguments[i])) continue;
                var expression = arguments[i].Expression;
                while (expression is PostfixUnaryExpressionSyntax p) expression = p.Operand;
                if (model.GetSymbolInfo(expression).Symbol is not IParameterSymbol { ContainingSymbol: IMethodSymbol method } parameter
                    || !plan.Removed.TryGetValue(Id(method), out var removed) || !removed.Contains(parameter.Ordinal))
                    continue;
                if (IsFallback(target)) file.Rewritten(invocation, "fallback is null", FileContext.Replace(arguments[i], "null"));
                else file.Rewritten(invocation, "the callee finds the bus", [.. Drop(arguments.Cast<SyntaxNode>().ToList(), [i])]);
            }
        }

        foreach (var statement in root.DescendantNodes().OfType<ExpressionStatementSyntax>())
        {
            if (Gone(statement) || statement.Expression is not AssignmentExpressionSyntax assignment) continue;
            var value = assignment.Right;
            while (value is PostfixUnaryExpressionSyntax p) value = p.Operand;
            if (!IsDiscard(model, assignment.Right) || !IsRemoved(plan, model, value)) continue;
            file.Rewritten(statement, "discard removed", FileContext.Replace(DiscardSpan(statement), ""));
        }

        foreach (var cref in root.DescendantNodes(descendIntoTrivia: true).OfType<NameMemberCrefSyntax>())
            CrefEdit(file, plan, model, cref, cref.Parameters, Gone);
        foreach (var cref in root.DescendantNodes(descendIntoTrivia: true).OfType<QualifiedCrefSyntax>())
            if (cref.Member is NameMemberCrefSyntax member)
                CrefEdit(file, plan, model, cref, member.Parameters, Gone);
    }

    private static bool IsRemoved(Plan plan, SemanticModel model, ExpressionSyntax expression) =>
        model.GetSymbolInfo(expression).Symbol is IParameterSymbol { ContainingSymbol: IMethodSymbol method } parameter
        && plan.Removed.TryGetValue(Id(method), out var removed) && removed.Contains(parameter.Ordinal);

    /// <summary>The statement with the comment lines that sit directly on it; a blank line ends them.</summary>
    private static TextSpan DiscardSpan(ExpressionStatementSyntax statement)
    {
        var text = statement.SyntaxTree.GetText();
        var line = text.Lines.GetLineFromPosition(statement.SpanStart).LineNumber;
        while (line > 0 && text.Lines[line - 1].ToString().TrimStart().StartsWith("//", StringComparison.Ordinal)) line--;
        return Tidy(text, TextSpan.FromBounds(text.Lines[line].Start, statement.FullSpan.End));
    }

    /// <summary>A deletion that leaves no doubled blank line, and none just inside a brace.</summary>
    private static TextSpan Tidy(SourceText text, TextSpan span)
    {
        var first = text.Lines.GetLineFromPosition(span.Start).LineNumber;
        var next = text.Lines.GetLineFromPosition(span.End).LineNumber;
        string Line(int i) => i < 0 || i >= text.Lines.Count ? "" : text.Lines[i].ToString().Trim();
        var above = Line(first - 1);
        if (above is "" or "{" && Line(next).Length == 0 && next < text.Lines.Count)
            return TextSpan.FromBounds(span.Start, text.Lines[next].EndIncludingLineBreak);
        if (above.Length == 0 && first > 0 && Line(next) == "}")
            return TextSpan.FromBounds(text.Lines[first - 1].Start, span.End);
        return span;
    }

    private static void CrefEdit(FileContext file, Plan plan, SemanticModel model, CrefSyntax cref, CrefParameterListSyntax? list, Func<SyntaxNode, bool> gone)
    {
        // The outer qualified cref is the one that binds.
        if (list is null || cref.Parent is QualifiedCrefSyntax || gone(cref)) return;
        if (model.GetSymbolInfo(cref).Symbol is not IMethodSymbol target || !plan.Removed.TryGetValue(Id(target), out var removed)) return;
        var drop = removed.Where(i => i < list.Parameters.Count).Order().ToList();
        if (drop.Count > 0) file.Rewritten(cref, "cref follows the signature", [.. Drop(list.Parameters.Cast<SyntaxNode>().ToList(), drop)]);
    }

    /// <summary>With fewer arguments, a same-named method that takes exactly that many would win over one that relies on a default.</summary>
    private static bool Rebinds(Plan plan, IMethodSymbol target, int arguments)
    {
        var id = Id(target);
        if (!plan.Overloads.TryGetValue(id, out var overloads)) return false;
        var mine = overloads.FirstOrDefault(o => o.Id == id).Parameters;
        if (mine is null) return false; // the forwarder itself: its survivor has its signature
        return mine.Count > arguments && overloads.Any(o => o.Id != id && o.Parameters.Count == arguments);
    }

    /// <summary>Removes the items at <paramref name="indices"/> (ascending) of a comma-separated list.</summary>
    private static IEnumerable<Edit> Drop(IReadOnlyList<SyntaxNode> items, IReadOnlyList<int> indices)
    {
        var lastKept = Enumerable.Range(0, items.Count).Where(i => !indices.Contains(i)).DefaultIfEmpty(-1).Max();
        foreach (var i in indices.Where(i => i < lastKept))
            yield return FileContext.Replace(TextSpan.FromBounds(items[i].SpanStart, items[i + 1].SpanStart), "");
        if (indices.Any(i => i > lastKept))
            yield return FileContext.Replace(TextSpan.FromBounds(lastKept < 0 ? items[0].SpanStart : items[lastKept].Span.End, items[^1].Span.End), "");
    }

    /// <summary>A member with its doc comment; comments that are not its own stay.</summary>
    private static TextSpan DeletionSpan(MethodDeclarationSyntax declaration)
    {
        var comments = declaration.GetLeadingTrivia()
            .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia) || t.IsDirective)
            .ToList();
        var start = comments.Count == 0 ? declaration.FullSpan.Start : comments[^1].FullSpan.End;
        return Tidy(declaration.SyntaxTree.GetText(), TextSpan.FromBounds(start, declaration.FullSpan.End));
    }

    private static IEnumerable<Edit> Widen(MethodDeclarationSyntax declaration, Accessibility width)
    {
        var keyword = width == Accessibility.Public ? "public" : "internal";
        var old = declaration.Modifiers.Where(m => m.IsKind(SyntaxKind.PrivateKeyword) || m.IsKind(SyntaxKind.InternalKeyword)).ToList();
        if (old.Count > 0)
            yield return FileContext.Replace(old[0], keyword);
        else if (declaration.Modifiers.Count > 0)
            yield return FileContext.Replace(new TextSpan(declaration.Modifiers[0].SpanStart, 0), keyword + " ");
    }

    /// <summary>
    /// The <c>&lt;param&gt;</c> entries of the removed parameters go. A sentence that points at one by
    /// <c>&lt;paramref&gt;</c> says what is true now: a game always has its bus.
    /// </summary>
    private static IEnumerable<Edit> DocEdits(MethodDeclarationSyntax declaration, HashSet<string> names)
    {
        foreach (var doc in declaration.GetLeadingTrivia().Select(t => t.GetStructure()).OfType<DocumentationCommentTriviaSyntax>())
        {
            var removed = new List<TextSpan>();
            var text = doc.SyntaxTree.GetText();
            foreach (var element in doc.DescendantNodes().OfType<XmlElementSyntax>())
            {
                if (element.StartTag.Name.ToString() != "param") continue;
                if (element.StartTag.Attributes.OfType<XmlNameAttributeSyntax>().FirstOrDefault()?.Identifier.Identifier.Text is not { } name || !names.Contains(name)) continue;
                var first = text.Lines.GetLineFromPosition(element.SpanStart);
                var last = text.Lines.GetLineFromPosition(element.Span.End);
                // Only when the element has its lines to itself.
                var alone = text.ToString(TextSpan.FromBounds(first.Start, element.SpanStart)).Trim() is "///"
                    && text.ToString(TextSpan.FromBounds(element.Span.End, last.End)).Trim().Length == 0;
                var span = alone ? TextSpan.FromBounds(first.Start, last.EndIncludingLineBreak) : element.Span;
                removed.Add(span);
                yield return FileContext.Replace(span, "");
            }

            var whole = text.ToString(doc.FullSpan);
            foreach (var name in names)
            {
                var reference = $"<paramref\\s+name=\"{Regex.Escape(name)}\"\\s*/>";
                const string Gap = @"((?:\s|///)+)";
                var pattern = new Regex(
                    $"(?<unused>{Gap}{reference}{Gap}is{Gap}not{Gap}used\\.)"
                    + $"|(?<when>\\b(?<w>[Ww])hen{Gap}{reference}{Gap}is{Gap}(?:supplied|non-null))"
                    + $"|(?<bus>{reference}(?:{Gap}\\(when{Gap}non-null\\))?)");
                foreach (Match match in pattern.Matches(whole))
                {
                    var span = new TextSpan(doc.FullSpan.Start + match.Index, match.Length);
                    if (removed.Any(r => r.OverlapsWith(span))) continue;
                    // The line breaks inside the match stay, so no line grows without bound.
                    var breaks = string.Concat(Regex.Matches(match.Value, @"\r?\n[ \t]*///").Select(b => b.Value));
                    string replacement;
                    if (match.Groups["unused"].Success) replacement = "";
                    else if (match.Groups["when"].Success) replacement = (match.Groups["w"].Value == "W" ? "In" : "in") + " a game" + breaks;
                    else replacement = (StartsSentence(whole, match.Index) ? "The" : "the") + " game's event bus" + breaks;
                    yield return FileContext.Replace(span, replacement);
                }
            }
        }
    }

    /// <summary>Whether what precedes <paramref name="index"/> in a doc comment ends a sentence or opens a block.</summary>
    private static bool StartsSentence(string doc, int index)
    {
        var before = Regex.Replace(doc[..index], @"(?:\s|///)+$", "");
        return before.Length == 0 || before.EndsWith('.') || Regex.IsMatch(before, "<(?:summary|para|remarks|item|description)>$");
    }
}

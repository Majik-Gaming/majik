using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Core.Tests.TestSupportGuards;

/// <summary>
/// #5136, #5141, #5190 — the places a test's outcome depends on the wall clock,
/// read from the bound code, so that a length behind a name, a variable or a
/// helper's parameter counts as the same length written in place.
/// <list type="bullet">
/// <item><c>sleep</c>: <c>Thread.Sleep</c>.</item>
/// <item><c>delay</c>: <c>Task.Delay</c>, unless its length is a named bound of
/// at least a minute (or infinite), or it runs on a <c>TimeProvider</c> other
/// than <c>TimeProvider.System</c>.</item>
/// <item><c>wait</c>: <c>Wait</c>, <c>WaitAsync</c>, <c>WaitOne</c>,
/// <c>WaitAll</c>, <c>WaitAny</c> or <c>SpinUntil</c> given a timeout under a
/// minute, unless it runs on such a <c>TimeProvider</c>.</item>
/// <item><c>cancel</c>: a <c>CancellationTokenSource</c> built with a length,
/// <c>CancelAfter</c>, or <c>TimeProvider.System.CreateCancellationTokenSource</c>.
/// It <b>fails closed</b>: a length the scan cannot read counts, and only a
/// length proved to be a minute or more (or infinite, or zero) does not.</item>
/// <item><c>limit</c>: an attribute argument <c>Timeout =</c> under a minute
/// (<c>[Fact(Timeout = 10_000)]</c>).</item>
/// <item><c>deadline</c>: a loop that compares the clock, in its own text or
/// in a method, local function or property it names whose body does (up to
/// three calls deep). A loop counts once.</item>
/// <item><c>stopwatch</c>: a stopwatch started or read for a duration.</item>
/// </list>
/// A length is followed through a helper's parameter to its calls in the
/// compilation and is the shortest positive argument given; a call it
/// cannot read, or no call, leaves the length unknown. A time limit given to an
/// engine type (<c>SeatPolicy.Timeout</c>, <c>SearchGate</c>) and
/// <c>HttpClient.Timeout</c> are not counted: those tests check the limit
/// itself on something that never finishes.
/// </summary>
internal static class WallClockScan
{
    private static readonly TimeSpan Bound = TimeSpan.FromMinutes(1);

    private static readonly CSharpParseOptions Parse = new(LanguageVersion.Preview);

    // What the SDK's implicit usings give every test project.
    private const string ImplicitUsings =
        "global using System; global using System.Collections.Generic; global using System.IO; " +
        "global using System.Linq; global using System.Threading; global using System.Threading.Tasks;";

    // A file naming none of these has nothing to bind.
    private static readonly string[] Words =
    {
        "Sleep", "Delay", "Wait", "SpinUntil", "Stopwatch", "Now", "Today", "TickCount", "GetTimestamp",
        "GetElapsedTime", "CancellationTokenSource", "CancelAfter", "Timeout",
    };

    // The names a clock read goes by: a name outside this set (and not a value
    // taken from the clock) is not worth binding.
    private static readonly HashSet<string> ClockNames = new(StringComparer.Ordinal)
    {
        "Now", "UtcNow", "Today", "TickCount", "TickCount64", "Elapsed", "ElapsedMilliseconds", "ElapsedTicks",
        "GetTimestamp", "GetElapsedTime", "GetUtcNow", "GetLocalNow",
    };

    // Helpers whose limit holds only when benchmarks are on are not followed.
    private const string BenchmarkType = "Benchmark";

    private const int MaxDepth = 8;
    private const int HelperDepth = 3;

    private static readonly Lazy<MetadataReference[]> References = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray());

    /// <summary>The sites of one project's files, by kind and file.
    /// <paramref name="shared"/> are another project's files whose names the
    /// code may use; they are not scanned.</summary>
    public static Dictionary<(string Kind, string File), int> Scan(
        IReadOnlyList<(string Path, string Code)> files, IReadOnlyList<(string Path, string Code)>? shared = null)
    {
        var trees = new List<(SyntaxTree Tree, string Code)>();
        foreach (var f in files) trees.Add((CSharpSyntaxTree.ParseText(f.Code, Parse, f.Path), f.Code));
        var scanned = trees.Select(t => t.Tree).ToList();
        foreach (var f in shared ?? []) trees.Add((CSharpSyntaxTree.ParseText(f.Code, Parse, f.Path), f.Code));

        var compilation = CSharpCompilation.Create(
            "WallClockScan",
            trees.Select(t => t.Tree).Append(CSharpSyntaxTree.ParseText(ImplicitUsings, Parse)),
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var world = new World(compilation, trees);
        var found = new Dictionary<(string Kind, string File), int>();
        for (var i = 0; i < files.Count; i++)
        {
            if (!Words.Any(w => files[i].Code.Contains(w, StringComparison.Ordinal))
                && !world.NamesAHelper(files[i].Code)
                && !world.NamesAGlobalAlias(files[i].Code)) continue;
            foreach (var kind in world.For(scanned[i]).Sites())
            {
                found[(kind, files[i].Path)] = found.GetValueOrDefault((kind, files[i].Path)) + 1;
            }
        }

        return found;
    }

    /// <summary>What the whole compilation knows: a reader per file, the helpers
    /// that compare the clock, and the calls of a method.</summary>
    private sealed class World
    {
        private readonly Dictionary<SyntaxTree, Reader> _readers = [];
        private readonly Dictionary<SyntaxTree, string> _code;
        private readonly Dictionary<IMethodSymbol, List<(SyntaxTree Tree, SeparatedSyntaxList<ArgumentSyntax> Arguments, bool Reduced)>?> _calls =
            new(SymbolEqualityComparer.Default);

        // Methods, local functions and properties whose body compares the clock,
        // directly or through a few calls, and their names.
        private readonly HashSet<SyntaxNode> _helpers = [];
        private readonly HashSet<string> _helperNames = new(StringComparer.Ordinal);

        public World(CSharpCompilation compilation, IReadOnlyList<(SyntaxTree Tree, string Code)> trees)
        {
            Compilation = compilation;
            Trees = trees;
            _code = trees.ToDictionary(t => t.Tree, t => t.Code);
            GlobalAliases = trees.Where(t => t.Code.Contains("global", StringComparison.Ordinal))
                .SelectMany(t => ((CompilationUnitSyntax)t.Tree.GetRoot()).Usings)
                .Where(u => u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
                .Select(TypeAlias).OfType<string>().ToHashSet(StringComparer.Ordinal);
            FindHelpers();
        }

        public CSharpCompilation Compilation { get; }

        public IReadOnlyList<(SyntaxTree Tree, string Code)> Trees { get; }

        public HashSet<string> GlobalAliases { get; }

        public Reader For(SyntaxTree tree)
        {
            if (!_readers.TryGetValue(tree, out var reader))
            {
                _readers[tree] = reader = new Reader(this, tree);
            }

            return reader;
        }

        public string CodeOf(SyntaxTree tree) => _code[tree];

        public bool NamesAHelper(string code) => _helperNames.Any(n => code.Contains(n, StringComparison.Ordinal));

        public bool NamesAGlobalAlias(string code) => GlobalAliases.Any(n => code.Contains(n, StringComparison.Ordinal));

        public bool IsHelperName(string name) => _helperNames.Contains(name);

        public bool IsHelper(ISymbol? symbol) =>
            symbol is not null && symbol.DeclaringSyntaxReferences.Any(r => _helpers.Contains(r.GetSyntax()));

        public static SyntaxNode? MemberOf(SyntaxNode node) =>
            node.Ancestors().FirstOrDefault(a => a is MethodDeclarationSyntax or LocalFunctionStatementSyntax or PropertyDeclarationSyntax);

        private static string? NameOf(SyntaxNode member) => member switch
        {
            MethodDeclarationSyntax m => m.Identifier.ValueText,
            LocalFunctionStatementSyntax l => l.Identifier.ValueText,
            PropertyDeclarationSyntax p => p.Identifier.ValueText,
            _ => null,
        };

        private static bool InBenchmark(SyntaxNode member) =>
            member.Ancestors().OfType<TypeDeclarationSyntax>().Any(t => t.Identifier.ValueText == BenchmarkType);

        private void FindHelpers()
        {
            // A body that compares a read of the clock.
            foreach (var (tree, code) in Trees)
            {
                if (!ClockNames.Any(n => code.Contains(n, StringComparison.Ordinal))) continue;
                var members = new HashSet<SyntaxNode>();
                foreach (var token in tree.GetRoot().DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken) && ClockNames.Contains(token.ValueText)
                        && token.Parent is { } parent && MemberOf(parent) is { } member && !InBenchmark(member))
                    {
                        members.Add(member);
                    }
                }

                var reader = For(tree);
                foreach (var member in members.Where(reader.ComparesTheClock))
                {
                    _helpers.Add(member);
                    _helperNames.Add(NameOf(member)!);
                }
            }

            // A body that names one of those, a few times over.
            for (var round = 0; round < HelperDepth && _helperNames.Count > 0; round++)
            {
                var added = new List<SyntaxNode>();
                foreach (var (tree, code) in Trees)
                {
                    if (!NamesAHelper(code)) continue;
                    foreach (var token in tree.GetRoot().DescendantTokens())
                    {
                        if (token.IsKind(SyntaxKind.IdentifierToken) && _helperNames.Contains(token.ValueText)
                            && token.Parent is SimpleNameSyntax name && MemberOf(name) is { } member
                            && !_helpers.Contains(member) && !InBenchmark(member)
                            && IsHelper(For(tree).Symbol(name)))
                        {
                            added.Add(member);
                        }
                    }
                }

                if (added.Count == 0) break;
                foreach (var member in added)
                {
                    _helpers.Add(member);
                    _helperNames.Add(NameOf(member)!);
                }
            }
        }

        /// <summary>Direct calls and their arguments, or null if the method can be called through a delegate.</summary>
        public List<(SyntaxTree Tree, SeparatedSyntaxList<ArgumentSyntax> Arguments, bool Reduced)>? CallsTo(IMethodSymbol method)
        {
            if (_calls.TryGetValue(method, out var known)) return known;

            var name = method.MethodKind == MethodKind.Constructor ? method.ContainingType.Name : method.Name;
            var calls = new List<(SyntaxTree, SeparatedSyntaxList<ArgumentSyntax>, bool)>();
            foreach (var (tree, code) in Trees)
            {
                if (method.MethodKind != MethodKind.Constructor && !code.Contains(name, StringComparison.Ordinal)) continue;
                var reader = For(tree);
                foreach (var node in tree.GetRoot().DescendantNodes())
                {
                    switch (node)
                    {
                        case InvocationExpressionSyntax call when NameOfCall(call.Expression) == name:
                            if (reader.Symbol(call) is IMethodSymbol target && IsTarget(target))
                            {
                                calls.Add((tree, call.ArgumentList.Arguments, target.ReducedFrom is not null));
                            }

                            break;
                        case SimpleNameSyntax reference when reference.Identifier.ValueText == name:
                            var expression = reference.Parent is MemberAccessExpressionSyntax access && access.Name == reference
                                ? access : (SyntaxNode)reference;
                            if (expression.Parent is not InvocationExpressionSyntax && reader.Symbol(reference) is IMethodSymbol referenced
                                && IsTarget(referenced)) return _calls[method] = null;
                            break;
                        case BaseObjectCreationExpressionSyntax created when method.MethodKind == MethodKind.Constructor:
                            AddConstructorCall(created, created.ArgumentList?.Arguments ?? default);
                            break;
                        case ConstructorInitializerSyntax initializer when method.MethodKind == MethodKind.Constructor:
                            AddConstructorCall(initializer, initializer.ArgumentList.Arguments);
                            break;
                        case PrimaryConstructorBaseTypeSyntax initializer when method.MethodKind == MethodKind.Constructor:
                            AddConstructorCall(initializer, initializer.ArgumentList.Arguments);
                            break;
                    }
                }

                void AddConstructorCall(SyntaxNode node, SeparatedSyntaxList<ArgumentSyntax> arguments)
                {
                    if (reader.Symbol(node) is IMethodSymbol ctor && IsTarget(ctor))
                    {
                        calls.Add((tree, arguments, false));
                    }
                }
            }

            return _calls[method] = calls;

            bool IsTarget(IMethodSymbol target) => SymbolEqualityComparer.Default.Equals(
                (target.ReducedFrom ?? target).OriginalDefinition, method.OriginalDefinition);
        }

        public static string? NameOfCall(ExpressionSyntax expression) => expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            MemberBindingExpressionSyntax bound => bound.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            _ => null,
        };

        public static string? LastName(TypeSyntax type) => type switch
        {
            QualifiedNameSyntax q => q.Right.Identifier.ValueText,
            SimpleNameSyntax s => s.Identifier.ValueText,
            AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
            _ => null,
        };

        public static string? TypeAlias(UsingDirectiveSyntax directive) =>
            directive.NamespaceOrType is { } type && LastName(type) is "Stopwatch" or "CancellationTokenSource"
                ? directive.Alias?.Name.Identifier.ValueText
                : null;
    }

    private sealed class Reader
    {
        private readonly World _world;
        private readonly CSharpCompilation _compilation;
        private readonly SyntaxTree _tree;
        private readonly SemanticModel _model;
        private bool _prepared;

        // Locals and fields holding a value taken from the clock, and their names.
        private readonly HashSet<ISymbol> _fromClock = new(SymbolEqualityComparer.Default);
        private readonly HashSet<string> _fromClockNames = new(StringComparer.Ordinal);

        // Parameters being followed to their calls, so that a helper calling
        // itself with its own parameter does not loop.
        private readonly HashSet<IParameterSymbol> _following = new(SymbolEqualityComparer.Default);

        public Reader(World world, SyntaxTree tree)
        {
            _world = world;
            _compilation = world.Compilation;
            _tree = tree;
            _model = _compilation.GetSemanticModel(tree);
        }

        public ISymbol? Symbol(SyntaxNode node) => _model.GetSymbolInfo(node).Symbol;

        /// <summary>Notes the locals and fields that hold a read of the clock.
        /// Once per file, in document order, so that a value built from another is known.</summary>
        private void Prepare()
        {
            if (_prepared) return;
            _prepared = true;
            foreach (var node in _tree.GetRoot().DescendantNodes())
            {
                switch (node)
                {
                    case VariableDeclaratorSyntax { Initializer.Value: { } value } declared when ReadsClock(value):
                        if (_model.GetDeclaredSymbol(declared) is { } local && HoldsATime(local)) Note(local);
                        break;
                    case AssignmentExpressionSyntax assigned when ReadsClock(assigned.Right):
                        if (Symbol(assigned.Left) is { } target && HoldsATime(target)) Note(target);
                        break;
                }
            }
        }

        private void Note(ISymbol symbol)
        {
            _fromClock.Add(symbol);
            _fromClockNames.Add(symbol.Name);
        }

        /// <summary>Whether a method, local function or property compares a read of the clock.</summary>
        public bool ComparesTheClock(SyntaxNode member)
        {
            Prepare();
            return member.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(IsClockComparison);
        }

        private bool IsClockComparison(BinaryExpressionSyntax comparison) =>
            comparison.Kind() is SyntaxKind.LessThanExpression or SyntaxKind.LessThanOrEqualExpression
                or SyntaxKind.GreaterThanExpression or SyntaxKind.GreaterThanOrEqualExpression
            && ReadsClock(comparison);

        public IEnumerable<string> Sites()
        {
            Prepare();
            var nodes = _tree.GetRoot().DescendantNodes().ToList();
            var aliases = nodes.OfType<UsingDirectiveSyntax>()
                .Select(World.TypeAlias).OfType<string>().Concat(_world.GlobalAliases)
                .ToHashSet(StringComparer.Ordinal);
            var code = _world.CodeOf(_tree);
            var mentionsTheTypes = code.Contains("Stopwatch", StringComparison.Ordinal)
                                   || code.Contains("CancellationTokenSource", StringComparison.Ordinal)
                                   || aliases.Any(a => code.Contains(a, StringComparison.Ordinal));
            var loops = new HashSet<SyntaxNode>();
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case InvocationExpressionSyntax call:
                        if (OfCall(call) is { } kind) yield return kind;
                        break;
                    case BaseObjectCreationExpressionSyntax created:
                        if (OfCreation(created, aliases, mentionsTheTypes) is { } made) yield return made;
                        break;
                    case AttributeArgumentSyntax { NameEquals.Name.Identifier.ValueText: "Timeout" } limit:
                        if (IsShort(Length(limit.Expression)) && limit.Parent?.Parent is AttributeSyntax attribute
                            && IsXunitTest(attribute)) yield return "limit";
                        break;
                }
            }

            // After the pass above, so that a deadline set below its loop's text is known.
            foreach (var comparison in nodes.OfType<BinaryExpressionSyntax>())
            {
                if (IsClockComparison(comparison)
                    && comparison.Ancestors().FirstOrDefault(a =>
                        a is WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax) is { } loop
                    && loops.Add(loop))
                {
                    yield return "deadline";
                }
            }

            // A loop that names a helper whose body compares the clock.
            foreach (var name in nodes.OfType<SimpleNameSyntax>())
            {
                if (_world.IsHelperName(name.Identifier.ValueText)
                    && name.Ancestors().FirstOrDefault(a =>
                        a is WhileStatementSyntax or DoStatementSyntax or ForStatementSyntax) is { } loop
                    && !loops.Contains(loop)
                    && _world.IsHelper(Symbol(name))
                    && loops.Add(loop))
                {
                    yield return "deadline";
                }
            }
        }

        private string? OfCall(InvocationExpressionSyntax call)
        {
            var name = World.NameOfCall(call.Expression);
            var arguments = call.ArgumentList.Arguments;
            switch (name)
            {
                case "Sleep" when Owner(call) == "System.Threading.Thread":
                    return "sleep";
                case "StartNew" or "GetTimestamp" when Owner(call) == "System.Diagnostics.Stopwatch":
                    return "stopwatch";
                case "Delay" when Owner(call) == "System.Threading.Tasks.Task" && arguments.Count > 0:
                    return OnATestClock(arguments) || IsNamedBound(arguments[0].Expression)
                        ? null
                        : "delay";
                // By name, not by owner: the receiver is often an engine type this
                // compilation does not hold.
                case "Wait" or "WaitAsync" or "WaitOne" or "WaitAll" or "WaitAny" or "SpinUntil":
                    return !OnATestClock(arguments)
                           && arguments.Any(a => IsShort(Length(a.Expression), unknownIsShort: false))
                        ? "wait"
                        : null;
                case "CancelAfter" when arguments.Count == 1 && Owner(call) == "System.Threading.CancellationTokenSource":
                    return Cancels(arguments[0].Expression) ? "cancel" : null;
                case "CreateCancellationTokenSource" when arguments.Count == 1
                    && call.Expression is MemberAccessExpressionSyntax { Expression: { } receiver }
                    && IsRealProvider(receiver):
                    return Cancels(arguments[0].Expression) ? "cancel" : null;
                default:
                    return null;
            }
        }

        private string? OfCreation(BaseObjectCreationExpressionSyntax created, HashSet<string> aliases, bool mentionsTheTypes)
        {
            if (created is ImplicitObjectCreationExpressionSyntax && !mentionsTheTypes) return null;
            // Ask the type only of a creation that may be one of the two: the
            // name written is theirs or an alias of theirs, or it is target-typed.
            if (created is ObjectCreationExpressionSyntax { Type: { } written }
                && World.LastName(written) is not ("Stopwatch" or "CancellationTokenSource")
                && !aliases.Contains(World.LastName(written) ?? ""))
            {
                return null;
            }

            var arguments = created.ArgumentList?.Arguments ?? default;
            var type = _model.GetTypeInfo(created).Type?.ToDisplayString();
            return type switch
            {
                "System.Diagnostics.Stopwatch" => "stopwatch",
                "System.Threading.CancellationTokenSource" when arguments.Count > 0
                    && !OnATestClock(arguments)
                    && Cancels((arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == "delay") ?? arguments[0]).Expression)
                    => "cancel",
                _ => null,
            };
        }

        /// <summary>Whether the length a source cancels after may be under a minute.
        /// It fails closed: a length nobody can read counts.</summary>
        private bool Cancels(ExpressionSyntax length) => IsShort(Length(length), unknownIsShort: true);

        private bool IsXunitTest(AttributeSyntax attribute)
        {
            for (var type = Symbol(attribute)?.ContainingType; type is not null; type = type.BaseType)
            {
                if (type.ToDisplayString() == "Xunit.FactAttribute") return true;
            }

            return false;
        }

        private static bool IsShort(TimeSpan? length, bool unknownIsShort = false) =>
            length is null ? unknownIsShort : length > TimeSpan.Zero && length < Bound;

        private string? Owner(InvocationExpressionSyntax call)
        {
            var info = _model.GetSymbolInfo(call);
            return (info.Symbol ?? info.CandidateSymbols.FirstOrDefault())?.ContainingType.ToDisplayString();
        }

        private bool OnATestClock(SeparatedSyntaxList<ArgumentSyntax> arguments) =>
            arguments.Any(a => IsTimeProvider(a.Expression) && !IsRealProvider(a.Expression));

        private bool IsRealProvider(ExpressionSyntax expression, int depth = 0)
        {
            if (depth > MaxDepth) return false;
            var model = expression.SyntaxTree == _tree ? _model : _compilation.GetSemanticModel(expression.SyntaxTree);
            var symbol = model.GetSymbolInfo(expression).Symbol;
            return symbol is IPropertySymbol { Name: "System" } && symbol.ContainingType.ToDisplayString() == "System.TimeProvider"
                || InitialValue(symbol) is { } value && IsRealProvider(value, depth + 1);
        }

        // A provider from a package this compilation does not hold is known by its name.
        private bool IsTimeProvider(ExpressionSyntax argument)
        {
            for (var type = _model.GetTypeInfo(argument).Type; type is not null; type = type.BaseType)
            {
                if (type.Name.EndsWith("TimeProvider", StringComparison.Ordinal)) return true;
            }

            return false;
        }

        /// <summary>A name for a length that only a hang reaches.</summary>
        private bool IsNamedBound(ExpressionSyntax argument) =>
            argument is IdentifierNameSyntax or MemberAccessExpressionSyntax
            && Symbol(argument) is not (ILocalSymbol { IsConst: false } or IFieldSymbol { IsStatic: false } or IParameterSymbol)
            && Length(argument) is { } length
            && (length >= Bound || length == Timeout.InfiniteTimeSpan);

        /// <summary>The length an expression gives, or null when only running
        /// the code would say. A bare number is milliseconds.</summary>
        public TimeSpan? Length(ExpressionSyntax expression, int depth = 0)
        {
            if (depth > MaxDepth) return null;
            var model = expression.SyntaxTree == _tree ? _model : _compilation.GetSemanticModel(expression.SyntaxTree);
            if (model.GetConstantValue(expression) is
                { HasValue: true, Value: int or long or short or byte or uint or ushort or double or float } number)
            {
                return TimeSpan.FromMilliseconds(Convert.ToDouble(number.Value));
            }

            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    return Length(parenthesized.Expression, depth + 1);
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax from } call
                    when call.ArgumentList.Arguments.Count == 1
                    && model.GetSymbolInfo(from.Expression).Symbol?.ToDisplayString() == "System.TimeSpan":
                    var unit = from.Name.Identifier.ValueText switch
                    {
                        "FromMilliseconds" => TimeSpan.FromMilliseconds(1),
                        "FromSeconds" => TimeSpan.FromSeconds(1),
                        "FromMinutes" => TimeSpan.FromMinutes(1),
                        "FromHours" => TimeSpan.FromHours(1),
                        "FromDays" => TimeSpan.FromDays(1),
                        _ => TimeSpan.Zero,
                    };
                    // The amount is a plain number, read as the bare number is.
                    return unit == TimeSpan.Zero || Length(call.ArgumentList.Arguments[0].Expression, depth + 1) is not { } amount
                        ? null
                        : unit * amount.TotalMilliseconds;
                case BaseObjectCreationExpressionSyntax { ArgumentList.Arguments: { Count: 3 } parts }
                    when model.GetTypeInfo(expression).Type?.ToDisplayString() == "System.TimeSpan":
                    var values = parts.Select(p => model.GetConstantValue(p.Expression).Value as int?).ToList();
                    return values.All(v => v is not null)
                        ? new TimeSpan(values[0]!.Value, values[1]!.Value, values[2]!.Value)
                        : null;
                case IdentifierNameSyntax or MemberAccessExpressionSyntax:
                    var symbol = model.GetSymbolInfo(expression).Symbol;
                    if (symbol?.ContainingType?.ToDisplayString() == "System.Threading.Timeout"
                        && symbol.Name == "InfiniteTimeSpan")
                    {
                        return Timeout.InfiniteTimeSpan;
                    }

                    if (symbol is IFieldSymbol { Name: "Zero", ContainingType: { } zero }
                        && zero.ToDisplayString() == "System.TimeSpan")
                    {
                        return TimeSpan.Zero;
                    }

                    if (symbol is IParameterSymbol parameter) return FollowToCalls(parameter, depth);

                    // A local, a readonly field or a static get-only property holds the
                    // length it was given. Only the static ones can name a bound.
                    return InitialValue(symbol) is { } value ? Length(value, depth + 1) : null;
                default:
                    return null;
            }
        }

        private static ExpressionSyntax? InitialValue(ISymbol? symbol) =>
            symbol is ILocalSymbol or IFieldSymbol { IsReadOnly: true } or IPropertySymbol { IsStatic: true, SetMethod: null }
                ? symbol.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).Select(s => s switch
                {
                    VariableDeclaratorSyntax v => v.Initializer?.Value,
                    PropertyDeclarationSyntax p => p.ExpressionBody?.Expression ?? p.Initializer?.Value ??
                        (p.AccessorList?.Accessors.FirstOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration)) switch
                        {
                            { ExpressionBody.Expression: { } expression } => expression,
                            { Body.Statements: [ReturnStatementSyntax { Expression: { } expression }] } => expression,
                            _ => null,
                        }),
                    _ => null,
                }).FirstOrDefault()
                : null;

        /// <summary>The shortest length a helper's parameter is given by its calls, or
        /// null when one call cannot be read or the helper is never called here.</summary>
        private TimeSpan? FollowToCalls(IParameterSymbol parameter, int depth)
        {
            // Only a number or a time is a length, and a method nothing overrides
            // or implements has its calls in view.
            if (parameter.ContainingSymbol is not IMethodSymbol
                {
                    MethodKind: MethodKind.Ordinary or MethodKind.LocalFunction or MethodKind.Constructor,
                    IsVirtual: false, IsAbstract: false, IsOverride: false,
                } method
                || method.ExplicitInterfaceImplementations.Length > 0
                || parameter.Type.SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Int64
                    or SpecialType.System_Double or SpecialType.System_Single)
                && parameter.Type.ToDisplayString() != "System.TimeSpan"
                || !_following.Add(parameter))
            {
                return null;
            }

            try
            {
                TimeSpan? shortest = null;
                if (_world.CallsTo(method) is not { } calls) return null;
                foreach (var (callTree, arguments, reduced) in calls)
                {
                    var ordinal = reduced ? parameter.Ordinal - 1 : parameter.Ordinal;
                    var argument = arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == parameter.Name)
                        ?? (ordinal >= 0 && ordinal < arguments.Count && arguments[ordinal].NameColon is null ? arguments[ordinal] : null);
                    TimeSpan? given;
                    if (argument is not null)
                    {
                        given = _world.For(callTree).Length(argument.Expression, depth + 1);
                    }
                    else
                    {
                        given = parameter is { HasExplicitDefaultValue: true, ExplicitDefaultValue: int or long or double }
                            ? TimeSpan.FromMilliseconds(Convert.ToDouble(parameter.ExplicitDefaultValue))
                            : null;
                    }

                    if (given is not { } length) return null;
                    // Zero and infinite never make a finite positive timeout safe.
                    if (shortest is null || length > TimeSpan.Zero && (shortest <= TimeSpan.Zero || length < shortest))
                        shortest = length;
                }

                return shortest;
            }
            finally
            {
                _following.Remove(parameter);
            }
        }

        // A number or a time can carry the clock on to a comparison; an object
        // that was merely built with a time stamp does not.
        private static bool HoldsATime(ISymbol symbol)
        {
            var type = symbol switch
            {
                ILocalSymbol local => local.Type,
                IFieldSymbol field => field.Type,
                IPropertySymbol property => property.Type,
                IParameterSymbol parameter => parameter.Type,
                _ => null,
            };
            if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
            {
                type = nullable.TypeArguments[0];
            }

            return type?.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64
                       or SpecialType.System_Double or SpecialType.System_DateTime
                   || type?.ToDisplayString() is "System.DateTimeOffset" or "System.TimeSpan";
        }

        /// <summary>Whether an expression takes its value from the wall clock.</summary>
        private bool ReadsClock(ExpressionSyntax expression) =>
            expression.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().Any(name =>
            {
                var text = name.Identifier.ValueText;
                if (!ClockNames.Contains(text) && !_fromClockNames.Contains(text)) return false;
                if (Symbol(name) is not { } symbol) return false;
                if (_fromClock.Contains(symbol)) return true;
                return (symbol.ContainingType?.ToDisplayString(), symbol.Name) switch
                {
                    ("System.DateTime", "Now" or "UtcNow" or "Today") => true,
                    ("System.DateTimeOffset", "Now" or "UtcNow") => true,
                    ("System.Environment", "TickCount" or "TickCount64") => true,
                    ("System.Diagnostics.Stopwatch",
                        "Elapsed" or "ElapsedMilliseconds" or "ElapsedTicks" or "GetTimestamp" or "GetElapsedTime") => true,
                    // The real provider only: a FakeTimeProvider's time is the test's own.
                    ("System.TimeProvider", "GetUtcNow" or "GetLocalNow" or "GetTimestamp") =>
                        name.Parent is MemberAccessExpressionSyntax of && IsRealProvider(of.Expression),
                    _ => false,
                };
            });
    }
}
